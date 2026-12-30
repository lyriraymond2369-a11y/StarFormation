using System;
using System.Globalization;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Keywords;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    public sealed partial class EnemyDetailPageView
    {
        private void BuildInfoTab(RectTransform rightPanel)
        {
            var panelGo = new GameObject("InfoTabRoot", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            panelGo.transform.SetParent(rightPanel, false);
            _infoTabRoot = panelGo;
            ConfigureMiddleContentRect(panelGo.GetComponent<RectTransform>());

            HorizontalLayoutGroup hlg = panelGo.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 14f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;

            // 左子栏：立绘 / 战术投影占位框（36%）
            Image portraitCard = TacticalUiTheme.CreatePanel(
                "EnemyPortraitFrame",
                panelGo.transform,
                ElevatedCardBg,
                new Color(EnemyOrangeAccent.r, EnemyOrangeAccent.g, EnemyOrangeAccent.b, 0.45f),
                1.5f);
            TacticalUiTheme.EnsureGridBackdropLayer(portraitCard.transform, 0.35f);
            LayoutElement portraitLe = portraitCard.gameObject.AddComponent<LayoutElement>();
            portraitLe.flexibleWidth = 0.36f;
            portraitLe.minWidth = 240f;

            var pImgGo = new GameObject("PortraitImage", typeof(RectTransform), typeof(Image));
            pImgGo.transform.SetParent(portraitCard.transform, false);
            StretchRect(pImgGo.GetComponent<RectTransform>(), 16f, 24f);
            _infoPortraitImage = pImgGo.GetComponent<Image>();
            _infoPortraitImage.preserveAspect = true;
            _infoPortraitImage.raycastTarget = false;
            pImgGo.SetActive(false);

            _infoPortraitFallbackText = TacticalUiTheme.CreateText(
                "PortraitFallback",
                portraitCard.transform,
                fontSourceText,
                26f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                richText: true,
                wrap: true);
            StretchRect(_infoPortraitFallbackText.rectTransform, 18f, 18f);
            _infoPortraitFallbackText.lineSpacing = 8f;

            // 右子栏：敌人定位标题 + 阵位建议 + 专有词条卡片（64%）
            var detailCol = new GameObject("InfoDetailColumn", typeof(RectTransform), typeof(VerticalLayoutGroup));
            detailCol.transform.SetParent(panelGo.transform, false);
            LayoutElement detailLe = detailCol.AddComponent<LayoutElement>();
            detailLe.flexibleWidth = 0.64f;
            detailLe.minWidth = 360f;

            VerticalLayoutGroup colVlg = detailCol.GetComponent<VerticalLayoutGroup>();
            colVlg.spacing = 12f;
            colVlg.childControlWidth = true;
            colVlg.childControlHeight = true;
            colVlg.childForceExpandWidth = true;
            colVlg.childForceExpandHeight = false;

            // 定位与阵位建议卡
            Image posCard = TacticalUiTheme.CreatePanel(
                "PositioningSummaryCard",
                detailCol.transform,
                ElevatedCardBg,
                new Color(EnemyAmberAccent.r, EnemyAmberAccent.g, EnemyAmberAccent.b, 0.50f),
                1.5f);
            LayoutElement posLe = posCard.gameObject.AddComponent<LayoutElement>();
            posLe.minHeight = 168f;
            posLe.preferredHeight = 176f;

            _infoPositioningText = TacticalUiTheme.CreateText(
                "PositioningText",
                posCard.transform,
                fontSourceText,
                18f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_infoPositioningText.rectTransform, 18f, 14f);
            _infoPositioningText.lineSpacing = 6f;
            AttachKeywordLinkHoverRelay(_infoPositioningText);

            // 专有词条卡片区
            Image customPanel = TacticalUiTheme.CreatePanel(
                "CustomKeywordsPanel",
                detailCol.transform,
                DeepBlueBg,
                TacticalUiTheme.SlateBorder,
                1.5f);
            LayoutElement customLe = customPanel.gameObject.AddComponent<LayoutElement>();
            customLe.flexibleHeight = 1f;
            customLe.minHeight = 220f;

            VerticalLayoutGroup customVlg = customPanel.gameObject.AddComponent<VerticalLayoutGroup>();
            customVlg.padding = new RectOffset(16, 16, 12, 14);
            customVlg.spacing = 10f;
            customVlg.childControlWidth = true;
            customVlg.childControlHeight = true;
            customVlg.childForceExpandWidth = true;
            customVlg.childForceExpandHeight = false;

            TextMeshProUGUI customHeader = TacticalUiTheme.CreateText(
                "CustomKeywordsHeader",
                customPanel.transform,
                fontSourceText,
                17f,
                EnemyOrangeAccent,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            customHeader.text = "> 敌方专有词条 // UNIQUE MECHANICS";
            LayoutElement chLe = customHeader.gameObject.AddComponent<LayoutElement>();
            chLe.minHeight = 26f;
            chLe.preferredHeight = 26f;

            var listGo = new GameObject("CustomKeywordListRoot", typeof(RectTransform), typeof(VerticalLayoutGroup));
            listGo.transform.SetParent(customPanel.transform, false);
            LayoutElement listLe = listGo.AddComponent<LayoutElement>();
            listLe.flexibleHeight = 1f;
            VerticalLayoutGroup listVlg = listGo.GetComponent<VerticalLayoutGroup>();
            listVlg.spacing = 10f;
            listVlg.childControlWidth = true;
            listVlg.childControlHeight = true;
            listVlg.childForceExpandWidth = true;
            listVlg.childForceExpandHeight = false;
            _infoCustomKeywordListRoot = listGo.transform;
        }

        private void BuildBaseStatsTab(RectTransform rightPanel)
        {
            var panelGo = new GameObject("BaseStatsTabRoot", typeof(RectTransform), typeof(VerticalLayoutGroup));
            panelGo.transform.SetParent(rightPanel, false);
            _baseStatsTabRoot = panelGo;
            ConfigureMiddleContentRect(panelGo.GetComponent<RectTransform>());

            VerticalLayoutGroup vlg = panelGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 14f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // 第一排（3 卡）：HP / ATK / DEF（带比例进度条）
            RectTransform row1 = CreateHorizontalRow("StatsRow1_HpAtkDef", panelGo.transform, 178f, 12f);
            _hpStatCard = CreateStatBarCard(row1, "HP", "生命上限", HpBarColor);
            _atkStatCard = CreateStatBarCard(row1, "ATK", "基础攻击", AtkBarColor);
            _defStatCard = CreateStatBarCard(row1, "DEF", "基础防御", DefBarColor);

            // 第二排（2 卡）：SPD + 【星律】上限（可视化频率格，标签可悬停解释）
            RectTransform row2 = CreateHorizontalRow("StatsRow2_SpdStarLaw", panelGo.transform, 186f, 12f);
            _spdStatCard = CreateStatBarCard(row2, "SPD", "出手速度", SpdBarColor);
            BuildStarLawFrequencyCard(row2);

            // 第三排（全宽）：暴击率 / 防暴率 / 格挡率 / 破击率 四格徽章
            Image rateCard = TacticalUiTheme.CreatePanel(
                "StatsRow3_CombatRates",
                panelGo.transform,
                ElevatedCardBg,
                new Color(EnemyOrangeAccent.r, EnemyOrangeAccent.g, EnemyOrangeAccent.b, 0.40f),
                1.5f);
            LayoutElement rateLe = rateCard.gameObject.AddComponent<LayoutElement>();
            rateLe.flexibleHeight = 1f;
            rateLe.minHeight = 152f;

            VerticalLayoutGroup rateVlg = rateCard.gameObject.AddComponent<VerticalLayoutGroup>();
            rateVlg.padding = new RectOffset(16, 16, 12, 14);
            rateVlg.spacing = 10f;
            rateVlg.childControlWidth = true;
            rateVlg.childControlHeight = true;
            rateVlg.childForceExpandWidth = true;
            rateVlg.childForceExpandHeight = false;

            TextMeshProUGUI rateHeader = TacticalUiTheme.CreateText(
                "RateHeader",
                rateCard.transform,
                fontSourceText,
                16f,
                EnemyAmberAccent,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            rateHeader.text = "> 攻防概率修正 // COMBAT RATES";
            LayoutElement rhLe = rateHeader.gameObject.AddComponent<LayoutElement>();
            rhLe.minHeight = 24f;
            rhLe.preferredHeight = 24f;

            var badgesRowGo = new GameObject("RatesGridRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            badgesRowGo.transform.SetParent(rateCard.transform, false);
            LayoutElement brLe = badgesRowGo.AddComponent<LayoutElement>();
            brLe.flexibleHeight = 1f;

            HorizontalLayoutGroup brLayout = badgesRowGo.GetComponent<HorizontalLayoutGroup>();
            brLayout.spacing = 10f;
            brLayout.childControlWidth = true;
            brLayout.childControlHeight = true;
            brLayout.childForceExpandWidth = true;
            brLayout.childForceExpandHeight = true;

            _critRateBadge = CreateRateBadge(badgesRowGo.transform, "暴击率", EnemyOrangeAccent);
            _critResistBadge = CreateRateBadge(badgesRowGo.transform, "防暴率", TacticalUiTheme.CyanGlow);
            _blockRateBadge = CreateRateBadge(badgesRowGo.transform, "格挡率", EnemyAmberAccent);
            _pierceRateBadge = CreateRateBadge(badgesRowGo.transform, "破击率", EnemyCrimsonAccent);

            panelGo.SetActive(false);
        }

        private StatBarCardBinding CreateStatBarCard(Transform parent, string codeLabel, string titleLabel, Color barColor)
        {
            Image card = TacticalUiTheme.CreatePanel(
                $"StatCard_{codeLabel}",
                parent,
                ElevatedCardBg,
                new Color(barColor.r, barColor.g, barColor.b, 0.45f),
                1.5f);

            TextMeshProUGUI titleTmp = TacticalUiTheme.CreateText(
                "Title",
                card.transform,
                fontSourceText,
                16f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            RectTransform tRect = titleTmp.rectTransform;
            tRect.anchorMin = new Vector2(0f, 0.72f);
            tRect.anchorMax = new Vector2(1f, 1f);
            tRect.offsetMin = new Vector2(16f, 0f);
            tRect.offsetMax = new Vector2(-16f, -10f);
            titleTmp.text = $"{titleLabel}  [{codeLabel}]";

            TextMeshProUGUI valueTmp = TacticalUiTheme.CreateText(
                "Value",
                card.transform,
                fontSourceText,
                36f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform vRect = valueTmp.rectTransform;
            vRect.anchorMin = new Vector2(0f, 0.34f);
            vRect.anchorMax = new Vector2(1f, 0.74f);
            vRect.offsetMin = new Vector2(16f, 0f);
            vRect.offsetMax = new Vector2(-16f, 0f);

            TextMeshProUGUI subTmp = TacticalUiTheme.CreateText(
                "SubLabel",
                card.transform,
                fontSourceText,
                14f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            RectTransform sRect = subTmp.rectTransform;
            sRect.anchorMin = new Vector2(0f, 0.18f);
            sRect.anchorMax = new Vector2(1f, 0.36f);
            sRect.offsetMin = new Vector2(16f, 0f);
            sRect.offsetMax = new Vector2(-16f, 0f);

            var trackGo = new GameObject("ProgressTrack", typeof(RectTransform), typeof(Image));
            trackGo.transform.SetParent(card.transform, false);
            RectTransform trackRect = trackGo.GetComponent<RectTransform>();
            trackRect.anchorMin = new Vector2(0f, 0f);
            trackRect.anchorMax = new Vector2(1f, 0f);
            trackRect.pivot = new Vector2(0.5f, 0f);
            trackRect.offsetMin = new Vector2(16f, 14f);
            trackRect.offsetMax = new Vector2(-16f, 24f);
            Image trackImg = trackGo.GetComponent<Image>();
            trackImg.color = BarTrackBg;
            trackImg.raycastTarget = false;

            var fillGo = new GameObject("ProgressFill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(trackGo.transform, false);
            RectTransform fillRect = fillGo.GetComponent<RectTransform>();
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = new Vector2(0.5f, 1f);
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;
            Image fillImg = fillGo.GetComponent<Image>();
            fillImg.color = barColor;
            fillImg.raycastTarget = false;

            return new StatBarCardBinding
            {
                ValueText = valueTmp,
                SubText = subTmp,
                BarFillRect = fillRect
            };
        }

        private void BuildStarLawFrequencyCard(Transform parent)
        {
            Image card = TacticalUiTheme.CreatePanel(
                "StatCard_StarLaw",
                parent,
                ElevatedCardBg,
                new Color(EnemyAmberAccent.r, EnemyAmberAccent.g, EnemyAmberAccent.b, 0.65f),
                1.8f);

            _starLawCardLabelText = TacticalUiTheme.CreateText(
                "StarLawLabel",
                card.transform,
                fontSourceText,
                17f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform lRect = _starLawCardLabelText.rectTransform;
            lRect.anchorMin = new Vector2(0f, 0.72f);
            lRect.anchorMax = new Vector2(0.65f, 1f);
            lRect.offsetMin = new Vector2(16f, 0f);
            lRect.offsetMax = new Vector2(-4f, -10f);
            _starLawCardLabelText.text = FormatKeywordRichText("【星律】上限  (悬停说明)", _keywordParser);
            AttachKeywordLinkHoverRelay(_starLawCardLabelText);

            _starLawCardValueText = TacticalUiTheme.CreateText(
                "StarLawValue",
                card.transform,
                fontSourceText,
                32f,
                EnemyAmberAccent,
                TextAlignmentOptions.Right,
                richText: true,
                wrap: false);
            RectTransform vRect = _starLawCardValueText.rectTransform;
            vRect.anchorMin = new Vector2(0.60f, 0.66f);
            vRect.anchorMax = new Vector2(1f, 1f);
            vRect.offsetMin = new Vector2(0f, 0f);
            vRect.offsetMax = new Vector2(-16f, -8f);

            // 可视化频率格（最多 6 格）
            var pipsRow = new GameObject("StarLawPipsRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            pipsRow.transform.SetParent(card.transform, false);
            RectTransform pRect = pipsRow.GetComponent<RectTransform>();
            pRect.anchorMin = new Vector2(0f, 0.30f);
            pRect.anchorMax = new Vector2(1f, 0.62f);
            pRect.offsetMin = new Vector2(16f, 0f);
            pRect.offsetMax = new Vector2(-16f, 0f);

            HorizontalLayoutGroup pLayout = pipsRow.GetComponent<HorizontalLayoutGroup>();
            pLayout.spacing = 8f;
            pLayout.childControlWidth = true;
            pLayout.childControlHeight = true;
            pLayout.childForceExpandWidth = true;
            pLayout.childForceExpandHeight = true;

            _starLawPips.Clear();
            for (int i = 0; i < 6; i++)
            {
                Image pip = TacticalUiTheme.CreatePanel($"StarLawPip_{i}", pipsRow.transform, BarTrackBg, TacticalUiTheme.SlateBorder, 1.2f);
                _starLawPips.Add(pip);
            }

            _starLawCardSubText = TacticalUiTheme.CreateText(
                "StarLawSub",
                card.transform,
                fontSourceText,
                14f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform subRect = _starLawCardSubText.rectTransform;
            subRect.anchorMin = new Vector2(0f, 0f);
            subRect.anchorMax = new Vector2(1f, 0.28f);
            subRect.offsetMin = new Vector2(16f, 8f);
            subRect.offsetMax = new Vector2(-16f, 0f);
            _starLawCardSubText.text = FormatKeywordRichText("积满【星频】抵达【星律】阈值后释放终极大招", _keywordParser);
            AttachKeywordLinkHoverRelay(_starLawCardSubText);
        }

        private RateBadgeBinding CreateRateBadge(Transform parent, string label, Color accentColor)
        {
            Image cell = TacticalUiTheme.CreatePanel(
                $"RateBadge_{label}",
                parent,
                DeepBlueBg,
                TacticalUiTheme.SlateBorder,
                1.2f);

            TextMeshProUGUI labelTmp = TacticalUiTheme.CreateText(
                "Label",
                cell.transform,
                fontSourceText,
                15f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Center,
                richText: false,
                wrap: false);
            RectTransform lRect = labelTmp.rectTransform;
            lRect.anchorMin = new Vector2(0f, 0.66f);
            lRect.anchorMax = new Vector2(1f, 1f);
            lRect.offsetMin = new Vector2(6f, 0f);
            lRect.offsetMax = new Vector2(-6f, -6f);
            labelTmp.text = label;

            TextMeshProUGUI valueTmp = TacticalUiTheme.CreateText(
                "Value",
                cell.transform,
                fontSourceText,
                26f,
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
                fontSourceText,
                13f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Center,
                richText: false,
                wrap: false);
            RectTransform nRect = noteTmp.rectTransform;
            nRect.anchorMin = new Vector2(0f, 0f);
            nRect.anchorMax = new Vector2(1f, 0.26f);
            nRect.offsetMin = new Vector2(6f, 4f);
            nRect.offsetMax = new Vector2(-6f, 0f);

            return new RateBadgeBinding
            {
                ValueText = valueTmp,
                NoteText = noteTmp,
                Border = cell.GetComponent<Outline>()
            };
        }

        private void BuildSpecialStatsTab(RectTransform rightPanel)
        {
            var panelGo = new GameObject("SpecialStatsTabRoot", typeof(RectTransform), typeof(VerticalLayoutGroup));
            panelGo.transform.SetParent(rightPanel, false);
            _specialStatsTabRoot = panelGo;
            ConfigureMiddleContentRect(panelGo.GetComponent<RectTransform>());

            VerticalLayoutGroup vlg = panelGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 12f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // 上半区：元素属性 + 职业被动（2 张并列卡）
            RectTransform topRow = CreateHorizontalRow("SpecialTopRow", panelGo.transform, 196f, 12f);

            Image elementCard = TacticalUiTheme.CreatePanel(
                "SpecialElementCard",
                topRow,
                ElevatedCardBg,
                new Color(EnemyOrangeAccent.r, EnemyOrangeAccent.g, EnemyOrangeAccent.b, 0.50f),
                1.5f);
            _specialElementCardText = TacticalUiTheme.CreateText(
                "SpecialElementText",
                elementCard.transform,
                fontSourceText,
                17f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_specialElementCardText.rectTransform, 16f, 12f);
            _specialElementCardText.lineSpacing = 5f;
            AttachKeywordLinkHoverRelay(_specialElementCardText);

            Image passiveCard = TacticalUiTheme.CreatePanel(
                "SpecialPassiveCard",
                topRow,
                ElevatedCardBg,
                new Color(EnemyAmberAccent.r, EnemyAmberAccent.g, EnemyAmberAccent.b, 0.50f),
                1.5f);
            _specialPassiveCardText = TacticalUiTheme.CreateText(
                "SpecialPassiveText",
                passiveCard.transform,
                fontSourceText,
                17f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_specialPassiveCardText.rectTransform, 16f, 12f);
            _specialPassiveCardText.lineSpacing = 5f;
            AttachKeywordLinkHoverRelay(_specialPassiveCardText);

            // 下半区：5 项核心概念词条速查卡（【星频】【星律】【星御】【七元法则】【共振】）
            Image glossaryPanel = TacticalUiTheme.CreatePanel(
                "CoreConceptGlossaryPanel",
                panelGo.transform,
                DeepBlueBg,
                TacticalUiTheme.SlateBorder,
                1.5f);
            LayoutElement gLe = glossaryPanel.gameObject.AddComponent<LayoutElement>();
            gLe.flexibleHeight = 1f;
            gLe.minHeight = 300f;

            VerticalLayoutGroup gVlg = glossaryPanel.gameObject.AddComponent<VerticalLayoutGroup>();
            gVlg.padding = new RectOffset(16, 16, 10, 12);
            gVlg.spacing = 8f;
            gVlg.childControlWidth = true;
            gVlg.childControlHeight = true;
            gVlg.childForceExpandWidth = true;
            gVlg.childForceExpandHeight = false;

            TextMeshProUGUI gHeader = TacticalUiTheme.CreateText(
                "GlossaryHeader",
                glossaryPanel.transform,
                fontSourceText,
                16f,
                EnemyOrangeAccent,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            gHeader.text = "> 星阵核心概念速查（悬停词条查看完整规则）";
            LayoutElement ghLe = gHeader.gameObject.AddComponent<LayoutElement>();
            ghLe.minHeight = 24f;
            ghLe.preferredHeight = 24f;

            for (int i = 0; i < CoreConceptKeywordTokens.Length; i++)
            {
                string token = CoreConceptKeywordTokens[i];
                string shortDesc = ResolveConceptShortSummary(token);

                Image rowCard = TacticalUiTheme.CreatePanel(
                    $"ConceptCard_{i}",
                    glossaryPanel.transform,
                    ElevatedCardBg,
                    new Color(EnemyAmberAccent.r, EnemyAmberAccent.g, EnemyAmberAccent.b, 0.30f),
                    1f);
                LayoutElement rLe = rowCard.gameObject.AddComponent<LayoutElement>();
                rLe.minHeight = 52f;
                rLe.flexibleHeight = 1f;

                TextMeshProUGUI conceptTmp = TacticalUiTheme.CreateText(
                    "ConceptText",
                    rowCard.transform,
                    fontSourceText,
                    15f,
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

        private void BuildDossierTab(RectTransform rightPanel)
        {
            var panelGo = new GameObject("DossierTabRoot", typeof(RectTransform), typeof(VerticalLayoutGroup));
            panelGo.transform.SetParent(rightPanel, false);
            _dossierTabRoot = panelGo;
            ConfigureMiddleContentRect(panelGo.GetComponent<RectTransform>());

            VerticalLayoutGroup vlg = panelGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 14f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            Image headerCard = TacticalUiTheme.CreatePanel(
                "DossierHeaderCard",
                panelGo.transform,
                ElevatedCardBg,
                new Color(EnemyCrimsonAccent.r, EnemyCrimsonAccent.g, EnemyCrimsonAccent.b, 0.55f),
                1.5f);
            LayoutElement hLe = headerCard.gameObject.AddComponent<LayoutElement>();
            hLe.minHeight = 104f;
            hLe.preferredHeight = 108f;

            _dossierHeaderText = TacticalUiTheme.CreateText(
                "DossierHeaderText",
                headerCard.transform,
                fontSourceText,
                22f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                richText: true,
                wrap: true);
            StretchRect(_dossierHeaderText.rectTransform, 20f, 12f);
            _dossierHeaderText.lineSpacing = 6f;

            Image metaCard = TacticalUiTheme.CreatePanel(
                "DossierMetaCard",
                panelGo.transform,
                ElevatedCardBg,
                TacticalUiTheme.SlateBorder,
                1.5f);
            LayoutElement mLe = metaCard.gameObject.AddComponent<LayoutElement>();
            mLe.minHeight = 152f;
            mLe.preferredHeight = 160f;

            _dossierMetaText = TacticalUiTheme.CreateText(
                "DossierMetaText",
                metaCard.transform,
                fontSourceText,
                18f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_dossierMetaText.rectTransform, 20f, 14f);
            _dossierMetaText.lineSpacing = 8f;
            AttachKeywordLinkHoverRelay(_dossierMetaText);

            Image archiveCard = TacticalUiTheme.CreatePanel(
                "DossierArchiveCard",
                panelGo.transform,
                DeepBlueBg,
                new Color(EnemyAmberAccent.r, EnemyAmberAccent.g, EnemyAmberAccent.b, 0.45f),
                1.5f);
            TacticalUiTheme.EnsureGridBackdropLayer(archiveCard.transform, 0.30f);
            LayoutElement aLe = archiveCard.gameObject.AddComponent<LayoutElement>();
            aLe.flexibleHeight = 1f;
            aLe.minHeight = 220f;

            _dossierArchiveBodyText = TacticalUiTheme.CreateText(
                "DossierArchiveBodyText",
                archiveCard.transform,
                fontSourceText,
                18f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_dossierArchiveBodyText.rectTransform, 20f, 16f);
            _dossierArchiveBodyText.lineSpacing = 8f;
            AttachKeywordLinkHoverRelay(_dossierArchiveBodyText);

            panelGo.SetActive(false);
        }

        private void RenderInfoTab(UnitPlacementInfo enemy, CharacterProfile profile, string roleName, string rowLabel)
        {
            Sprite detailPortrait = enemy.PortraitSprite != null
                ? enemy.PortraitSprite
                : CharacterPortraitLibrary.LoadPortrait(enemy.UnitId);
            if (detailPortrait != null && _infoPortraitImage != null)
            {
                _infoPortraitImage.preserveAspect = true;
                _infoPortraitImage.sprite = detailPortrait;
                _infoPortraitImage.gameObject.SetActive(true);
                if (_infoPortraitFallbackText != null)
                {
                    _infoPortraitFallbackText.gameObject.SetActive(false);
                }
            }
            else
            {
                if (_infoPortraitImage != null)
                {
                    _infoPortraitImage.sprite = null;
                    _infoPortraitImage.gameObject.SetActive(false);
                }

                if (_infoPortraitFallbackText != null)
                {
                    _infoPortraitFallbackText.gameObject.SetActive(true);
                    string bossMark = enemy.IsBoss ? "<color=#F59E0B>[SECTOR BOSS]</color>\n" : "<color=#F97316>[HOSTILE UNIT]</color>\n";
                    _infoPortraitFallbackText.text =
                        $"{bossMark}<b>{profile.DisplayName}</b>\n<size=16><color=#94A3B8>{profile.Title}\n{rowLabel} · #{enemy.SlotIndex}</color></size>";
                }
            }

            if (_infoPositioningText != null)
            {
                string advice = ResolveFormationPositionAdvice(enemy.RoleType, enemy.IsBoss);
                string raw =
                    $"<color=#F59E0B><b>> 敌方定位 // {profile.Title}（{roleName}）</b></color>\n"
                    + $"当前站位：{rowLabel} #{enemy.SlotIndex}\n"
                    + $"战术特征：{advice}\n"
                    + $"能量节奏：通过【星频】充能至【星律】上限（{enemy.MaxUltimatePoints} 格）释放终结技。";
                _infoPositioningText.text = FormatKeywordRichText(raw, _keywordParser, profile.CustomKeywords);
            }

            ClearInfoCustomKeywordCards();
            if (_infoCustomKeywordListRoot == null)
            {
                return;
            }

            if (profile.CustomKeywords == null || profile.CustomKeywords.Count == 0)
            {
                Image emptyCard = TacticalUiTheme.CreatePanel(
                    "EmptyCustomKeywordCard",
                    _infoCustomKeywordListRoot,
                    ElevatedCardBg,
                    TacticalUiTheme.SlateBorder,
                    1f);
                LayoutElement le = emptyCard.gameObject.AddComponent<LayoutElement>();
                le.minHeight = 76f;
                TextMeshProUGUI emptyTxt = TacticalUiTheme.CreateText(
                    "EmptyText",
                    emptyCard.transform,
                    fontSourceText,
                    16f,
                    TacticalUiTheme.TextMuted,
                    TextAlignmentOptions.MidlineLeft,
                    richText: true,
                    wrap: true);
                StretchRect(emptyTxt.rectTransform, 14f, 10f);
                emptyTxt.text = "该敌方目标暂无专属词条；请查看底部技能槽与「特殊属性」了解职业被动与【七元法则】交互。";
                AttachKeywordLinkHoverRelay(emptyTxt);
                _infoCustomKeywordCards.Add(emptyCard.gameObject);
                return;
            }

            for (int i = 0; i < profile.CustomKeywords.Count; i++)
            {
                CharacterCustomKeyword kw = profile.CustomKeywords[i];
                if (kw == null)
                {
                    continue;
                }

                Image kwCard = TacticalUiTheme.CreatePanel(
                    $"CustomKeywordCard_{i}",
                    _infoCustomKeywordListRoot,
                    ElevatedCardBg,
                    new Color(KeywordTooltipCardView.CustomKeywordAccentColor.r, KeywordTooltipCardView.CustomKeywordAccentColor.g, KeywordTooltipCardView.CustomKeywordAccentColor.b, 0.55f),
                    1.2f);
                LayoutElement le = kwCard.gameObject.AddComponent<LayoutElement>();
                le.minHeight = 84f;

                TextMeshProUGUI kwTxt = TacticalUiTheme.CreateText(
                    "CustomKeywordText",
                    kwCard.transform,
                    fontSourceText,
                    16f,
                    TacticalUiTheme.TextPrimary,
                    TextAlignmentOptions.TopLeft,
                    richText: true,
                    wrap: true);
                StretchRect(kwTxt.rectTransform, 14f, 10f);
                kwTxt.lineSpacing = 4f;
                string displayName = KeywordDisplayGlossary.FormatDisplayName(kw.Name);
                string descRich = FormatKeywordRichText(kw.Description, _keywordParser, profile.CustomKeywords);
                kwTxt.text = $"<color={KeywordTooltipCardView.CustomKeywordColorHex}><b>【{displayName}】</b></color>  <color=#94A3B8>[专有词条]</color>\n{descRich}";
                AttachKeywordLinkHoverRelay(kwTxt);
                _infoCustomKeywordCards.Add(kwCard.gameObject);
            }
        }

        private void RenderBaseStatsTab(UnitPlacementInfo enemy)
        {
            float hpBaseline = enemy.IsBoss ? 500f : 240f;
            UpdateStatBarCard(_hpStatCard, $"{enemy.CurrentHp}/{enemy.MaxHp}", enemy.MaxHp, hpBaseline, $"上限基线 {(int)hpBaseline}");
            UpdateStatBarCard(_atkStatCard, enemy.Attack.ToString(CultureInfo.InvariantCulture), enemy.Attack, 45f, "参考基线 45");
            UpdateStatBarCard(_defStatCard, enemy.Defense.ToString(CultureInfo.InvariantCulture), enemy.Defense, 24f, "参考基线 24");
            UpdateStatBarCard(
                _spdStatCard,
                enemy.Speed.ToString(CultureInfo.InvariantCulture),
                enemy.Speed,
                22f,
                enemy.Speed >= 15 ? "高速先手威胁" : (enemy.Speed >= 10 ? "常规出手节奏" : "后手重装节奏"));

            if (_starLawCardValueText != null)
            {
                _starLawCardValueText.text = $"<b>{enemy.MaxUltimatePoints}</b> <size=16><color=#94A3B8>格</color></size>";
            }

            int clampedPips = Mathf.Clamp(enemy.MaxUltimatePoints, 0, _starLawPips.Count);
            for (int i = 0; i < _starLawPips.Count; i++)
            {
                Image pip = _starLawPips[i];
                if (pip == null)
                {
                    continue;
                }

                bool active = i < clampedPips;
                pip.color = active ? EnemyAmberAccent : BarTrackBg;
                Outline pipOutline = pip.GetComponent<Outline>();
                if (pipOutline != null)
                {
                    pipOutline.effectColor = active ? EnemyOrangeAccent : TacticalUiTheme.SlateBorder;
                }
            }

            double defaultCrit = CharacterBase.GetDefaultCritRate(enemy.RoleType);
            double defaultCritResist = CharacterBase.GetDefaultCritResist(enemy.RoleType);
            double defaultBlock = CharacterBase.GetDefaultBlockRate(enemy.RoleType);
            double defaultPierce = CharacterBase.GetDefaultPierceRate(enemy.RoleType);

            UpdateRateBadge(_critRateBadge, enemy.CritRate, Math.Abs(enemy.CritRate - defaultCrit) > 0.0001);
            UpdateRateBadge(_critResistBadge, enemy.CritResist, Math.Abs(enemy.CritResist - defaultCritResist) > 0.0001);
            UpdateRateBadge(_blockRateBadge, enemy.BlockRate, Math.Abs(enemy.BlockRate - defaultBlock) > 0.0001);
            UpdateRateBadge(_pierceRateBadge, enemy.PierceRate, Math.Abs(enemy.PierceRate - defaultPierce) > 0.0001);
        }

        private void RenderSpecialStatsTab(UnitPlacementInfo enemy, CharacterProfile profile)
        {
            if (_specialElementCardText != null)
            {
                string elementName = ElementTypeUtility.FormatDisplayName(enemy.Element);
                string elementHex = GetElementColorHex(enemy.Element);
                string attachMode = enemy.Element == ElementType.None
                    ? "无元素相态（纯物理/星阵直伤）"
                    : (enemy.Element.IsDirectlyAttachable()
                        ? "可直接附着型（攻击可挂底元素触发【共振】）"
                        : "干涉触发型（攻击触发既有附着元素反应）");

                string raw =
                    $"<color=#F97316><b>> 元素属性 // ELEMENT</b></color>\n"
                    + $"相态属性：<color={elementHex}><b>{elementName}</b></color>\n"
                    + $"附着特性：{attachMode}\n"
                    + $"法则关联：【七元法则】 / 【共振】";
                _specialElementCardText.text = FormatKeywordRichText(raw, _keywordParser, profile.CustomKeywords);
            }

            if (_specialPassiveCardText != null)
            {
                string passiveName = ResolvePassiveDisplayName(enemy, profile);
                string passiveDesc = ResolvePassiveDescription(enemy, profile);
                string rolePassiveToken = FormatRolePassiveToken(enemy.RoleType);
                string raw =
                    $"<color=#F59E0B><b>> 职业被动 // PASSIVE</b></color>\n"
                    + $"<b>{passiveName}</b>  {rolePassiveToken}\n"
                    + $"{passiveDesc}";
                _specialPassiveCardText.text = FormatKeywordRichText(raw, _keywordParser, profile.CustomKeywords);
            }
        }

        private void RenderDossierTab(
            UnitPlacementInfo enemy,
            CharacterProfile profile,
            string roleName,
            string elementName,
            string rowLabel)
        {
            if (_dossierHeaderText != null)
            {
                string threatLevel = enemy.IsBoss ? "SECTOR BOSS // 极危首领" : "HOSTILE // 星罗遗骸单位";
                _dossierHeaderText.text =
                    $"<color=#F97316><size=15>{threatLevel}</size></color>\n"
                    + $"<b>{profile.DisplayName}</b>  <color=#94A3B8>UNIT-ID: {enemy.UnitId}</color>";
            }

            if (_dossierMetaText != null)
            {
                string metaRaw =
                    $"序列编号：{enemy.UnitId}    |    阵法站位：{rowLabel} #{enemy.SlotIndex}\n"
                    + $"目标定位：{profile.Title}（{roleName}）    |    星级评定：{RarityTierUtility.FormatLabel(enemy.Rarity)}\n"
                    + $"元素谱系：{elementName}（【七元法则】）    |    固有【星律】：{enemy.MaxUltimatePoints} 格 / 【星御】防护";
                _dossierMetaText.text = FormatKeywordRichText(metaRaw, _keywordParser, profile.CustomKeywords);
            }

            if (_dossierArchiveBodyText != null)
            {
                string bodyRaw =
                    "<color=#F59E0B><b>> 星罗遗骸 // REMNANT ARCHIVE</b></color>\n"
                    + $"观测目标「{profile.DisplayName}」归属于失落星域的「星罗遗骸」失控自律编组。"
                    + "其核心回路仍以古老【星频】驱动，当能量累积达到【星律】阈值时，会引发高危【共振】并展开压制打击。\n\n"
                    + "<color=#94A3B8>[ 完整敌方渊源与星罗遗骸解密档案待后续章节剧情接入 ]</color>";
                _dossierArchiveBodyText.text = FormatKeywordRichText(bodyRaw, _keywordParser, profile.CustomKeywords);
            }
        }

        private string ResolveConceptShortSummary(string bracketedToken)
        {
            if (_keywordParser.TryParseSingleToken(bracketedToken, out KeywordTextToken token)
                && token.IsKeyword
                && token.Keyword != null)
            {
                return token.Keyword.ShortDescription;
            }

            return string.Empty;
        }

        private void ClearInfoCustomKeywordCards()
        {
            for (int i = 0; i < _infoCustomKeywordCards.Count; i++)
            {
                if (_infoCustomKeywordCards[i] != null)
                {
                    DestroyObjectSafe(_infoCustomKeywordCards[i]);
                }
            }

            _infoCustomKeywordCards.Clear();
        }

        private static void UpdateStatBarCard(StatBarCardBinding card, string displayValue, int numericValue, float maxReference, string subLabel)
        {
            if (card == null)
            {
                return;
            }

            if (card.ValueText != null)
            {
                card.ValueText.text = $"<b>{displayValue}</b>";
            }

            if (card.SubText != null)
            {
                card.SubText.text = subLabel ?? string.Empty;
            }

            if (card.BarFillRect != null)
            {
                float ratio = maxReference > 0f ? Mathf.Clamp01(numericValue / maxReference) : 0f;
                card.BarFillRect.anchorMax = new Vector2(Mathf.Max(0.06f, ratio), 1f);
            }
        }

        private static void UpdateRateBadge(RateBadgeBinding badge, double rate, bool isOverridden)
        {
            if (badge == null)
            {
                return;
            }

            if (badge.ValueText != null)
            {
                badge.ValueText.text = $"<b>{FormatRatePercent(rate)}</b>";
            }

            if (badge.NoteText != null)
            {
                badge.NoteText.text = isOverridden ? "专属特化" : "职业默认";
                badge.NoteText.color = isOverridden ? EnemyAmberAccent : TacticalUiTheme.TextMuted;
            }

            if (badge.Border != null)
            {
                badge.Border.effectColor = isOverridden
                    ? new Color(EnemyAmberAccent.r, EnemyAmberAccent.g, EnemyAmberAccent.b, 0.75f)
                    : TacticalUiTheme.SlateBorder;
            }
        }

        private static string FormatRatePercent(double rate)
        {
            if (double.IsNaN(rate) || double.IsInfinity(rate) || rate < 0.0)
            {
                return "0%";
            }

            double rounded = Math.Round(rate * 100.0, 1, MidpointRounding.AwayFromZero);
            return $"{rounded.ToString("0.#", CultureInfo.InvariantCulture)}%";
        }

        private static string FormatDepthRowLabel(int slotIndex)
        {
            if (slotIndex <= 3)
            {
                return "前排";
            }

            if (slotIndex <= 6)
            {
                return "中排";
            }

            return "后排";
        }

        private static string ResolveFormationPositionAdvice(RoleType roleType, bool isBoss)
        {
            if (isBoss)
            {
                return "多阶段核心首领，建议优先处理前排护盾/援护单位，留好爆发与驱散节奏。";
            }

            switch (roleType)
            {
                case RoleType.Tank:
                    return "前排承伤核心，拥有较高防御与格挡，建议以破击、元素反应或穿透伤害快速击穿。";
                case RoleType.DPS:
                    return "高威胁主力输出，身板偏脆但爆发惊人，建议利用点杀或控制打断其【星律】节奏。";
                case RoleType.Speedster:
                    return "高机动先手干扰单位，优先压制我方出手权，建议注意前排承伤与速度差。";
                default:
                    return "攻防均衡的多面手单位，擅长协同阵型维持持续压制。";
            }
        }

        private static string FormatRolePassiveToken(RoleType roleType)
        {
            switch (roleType)
            {
                case RoleType.Tank:
                    return "【坦克被动】";
                case RoleType.DPS:
                    return "【主攻被动】";
                case RoleType.Speedster:
                    return "【速攻被动】";
                default:
                    return "【均衡被动】";
            }
        }

        private static string ResolvePassiveDisplayName(UnitPlacementInfo enemy, CharacterProfile profile)
        {
            if (profile != null && !string.IsNullOrWhiteSpace(profile.PassiveName))
            {
                return profile.PassiveName;
            }

            return CharacterProfileCatalog.GetRolePassiveName(enemy.RoleType);
        }

        private static string ResolvePassiveDescription(UnitPlacementInfo enemy, CharacterProfile profile)
        {
            if (profile != null
                && !string.IsNullOrWhiteSpace(profile.PassiveDescription)
                && !StringComparer.Ordinal.Equals(profile.PassiveDescription, "待实装"))
            {
                return profile.PassiveDescription;
            }

            return CharacterProfileCatalog.GetRolePassiveDescription(enemy.RoleType);
        }

        private static string GetElementColorHex(ElementType element)
        {
            switch (element)
            {
                case ElementType.Pyro:
                    return "#F87171";
                case ElementType.Hydro:
                    return "#38BDF8";
                case ElementType.Electro:
                    return "#C084FC";
                case ElementType.Cryo:
                    return "#67E8F9";
                case ElementType.Anemo:
                    return "#34D399";
                case ElementType.Geo:
                    return "#F59E0B";
                case ElementType.Dendro:
                    return "#84CC16";
                default:
                    return "#CBD5E1";
            }
        }
    }
}
