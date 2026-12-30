using System;
using System.Collections.Generic;
using System.Text;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Draft;
using StarGrid.Core.Keywords;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    public sealed partial class CharacterInfoPageView
    {
        private void RenderSelectedUnit(UnitTemplate unit)
        {
            CharacterProfile profile = CharacterProfileCatalog.Default.Resolve(unit.UnitId, unit.RoleType, TeamSide.Player);
            RarityTier rarity = ResolveEffectiveRarity(unit, profile);
            ElementType element = ResolveEffectiveElement(unit, profile);
            string roleName = UnitSlotView.FormatRoleShortName(unit.RoleType);
            int maxUltimatePoints = unit.MaxUltimatePoints ?? CharacterBase.GetDefaultMaxUltimatePoints(unit.RoleType);
            int combatRating = CalculateCombatRating(unit);

            // 保持既有序列化文本字段赋值（兼容历史引用）
            if (displayNameText != null)
            {
                displayNameText.text = profile.DisplayName;
            }

            if (titleText != null)
            {
                titleText.richText = true;
                titleText.text = $"{profile.Title} · {RarityTierUtility.FormatRichTextLabel(rarity)}";
            }

            Sprite portrait = ResolvePortraitSprite(unit.UnitId);
            bool hasPortrait = portrait != null;

            if (portraitImage != null)
            {
                portraitImage.preserveAspect = true;
                portraitImage.sprite = portrait;
                portraitImage.gameObject.SetActive(hasPortrait);
            }

            if (portraitFallbackNameText != null)
            {
                portraitFallbackNameText.text = profile.DisplayName;
                portraitFallbackNameText.gameObject.SetActive(!hasPortrait);
            }

            if (statsSummaryText != null)
            {
                string plainSummary = BuildStatsSummaryText(unit, profile);
                statsSummaryText.richText = true;
                statsSummaryText.text = FormatKeywordRichText(plainSummary, _keywordParser);
            }

            if (basicAttackSlotLabel != null)
            {
                basicAttackSlotLabel.text = profile.BasicAttackName;
            }

            if (passiveSlotLabel != null)
            {
                passiveSlotLabel.text = PassiveSlotSimpleLabel;
            }

            if (ultimateSlotLabel != null)
            {
                ultimateSlotLabel.text = profile.UltimateName;
            }

            if (_ultimateSlotCostBadgeText != null)
            {
                _ultimateSlotCostBadgeText.text = $"星律 {maxUltimatePoints}";
            }

            // 刷新 T26.6 模块化内容
            RenderTopMetricsBar(profile, rarity, element, roleName, combatRating, maxUltimatePoints);
            RenderInfoTabDetails(unit, profile, rarity, element, roleName);
            RenderModularStatsCards(unit, maxUltimatePoints);
            RenderSpecialStatsTab(unit, profile, element);
            RenderDossierTab(unit, profile, rarity, element, roleName, maxUltimatePoints);
        }

        private void RenderTopMetricsBar(
            CharacterProfile profile,
            RarityTier rarity,
            ElementType element,
            string roleName,
            int combatRating,
            int maxUltimatePoints)
        {
            if (_topUnitNameText != null)
            {
                _topUnitNameText.text = $"<b>{profile.DisplayName}</b>";
            }

            if (_topMetaTagsText != null)
            {
                string elementColorHex = GetElementColorHex(element);
                string elementName = ElementTypeUtility.FormatDisplayName(element);
                string rarityRich = RarityTierUtility.FormatRichTextLabel(rarity);
                _topMetaTagsText.text =
                    $"{profile.Title}  |  <color=#22D3EE>{roleName}</color>  |  "
                    + $"<color={elementColorHex}>{elementName}相态</color>  |  {rarityRich}";
            }

            if (_topCombatRatingText != null)
            {
                _topCombatRatingText.text =
                    $"<color=#94A3B8><size=14>综合评分</size></color>\n"
                    + $"<color=#F59E0B><size=26><b>{combatRating}</b></size></color>";
            }

            if (_topStarLawBadgeText != null)
            {
                string rawBadge = $"【星律】上限\n<color=#22D3EE><size=26><b>{maxUltimatePoints}</b></size></color>";
                _topStarLawBadgeText.text = FormatKeywordRichText(rawBadge, _keywordParser);
            }
        }

        private void RenderInfoTabDetails(
            UnitTemplate unit,
            CharacterProfile profile,
            RarityTier rarity,
            ElementType element,
            string roleName)
        {
            if (_infoRoleSummaryText != null)
            {
                string passiveName = ResolvePassiveDisplayName(unit, profile);
                string elementHex = GetElementColorHex(element);
                string elementName = ElementTypeUtility.FormatDisplayName(element);
                string summary =
                    $"<color=#22D3EE><b>> 战术定位</b></color>\n"
                    + $"定位：{profile.Title}（{roleName}）  |  星级：{RarityTierUtility.FormatLabel(rarity)}\n"
                    + $"相态：<color={elementHex}><b>{elementName}</b></color>（归属【七元法则】）\n"
                    + $"核心被动：{passiveName}\n"
                    + $"普攻倍率：{CharacterProfile.FormatMultiplierLine(profile.BasicAttackMultiplier)}";
                _infoRoleSummaryText.text = FormatKeywordRichText(summary, _keywordParser);
            }

            if (_infoCustomKeywordListRoot == null)
            {
                return;
            }

            ClearInfoCustomKeywordCards();
            TMP_Text fontSource = ResolveFontSource();

            if (profile.CustomKeywords == null || profile.CustomKeywords.Count == 0)
            {
                Image emptyCard = TacticalUiTheme.CreatePanel(
                    "NoCustomKeywordCard",
                    _infoCustomKeywordListRoot,
                    ElevatedCardBg,
                    TacticalUiTheme.SlateBorder,
                    1f);
                LayoutElement emptyLe = emptyCard.gameObject.AddComponent<LayoutElement>();
                emptyLe.minHeight = 76f;

                TextMeshProUGUI emptyText = TacticalUiTheme.CreateText(
                    "EmptyText",
                    emptyCard.transform,
                    fontSource,
                    16f,
                    TacticalUiTheme.TextMuted,
                    TextAlignmentOptions.MidlineLeft,
                    richText: true,
                    wrap: true);
                StretchRect(emptyText.rectTransform, 14f, 10f);
                emptyText.text = FormatKeywordRichText(
                    "当前星灵采用标准星阵构型，无独立专有词条。\n可悬停下方技能槽或切换至「特殊属性」查看【星律】【星频】等规则。",
                    _keywordParser);
                AttachKeywordLinkHoverRelay(emptyText);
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
                    new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.55f),
                    1.2f);
                LayoutElement kwLe = kwCard.gameObject.AddComponent<LayoutElement>();
                kwLe.minHeight = 82f;

                TextMeshProUGUI kwText = TacticalUiTheme.CreateText(
                    "CustomKeywordText",
                    kwCard.transform,
                    fontSource,
                    16f,
                    TacticalUiTheme.TextPrimary,
                    TextAlignmentOptions.TopLeft,
                    richText: true,
                    wrap: true);
                StretchRect(kwText.rectTransform, 14f, 10f);
                kwText.lineSpacing = 4f;
                string displayName = KeywordDisplayGlossary.FormatDisplayName(kw.Name);
                string formattedDesc = FormatKeywordRichText(kw.Description, _keywordParser);
                kwText.text = $"<color=#22D3EE><b>【{displayName}】</b></color>\n{formattedDesc}";
                AttachKeywordLinkHoverRelay(kwText);
                _infoCustomKeywordCards.Add(kwCard.gameObject);
            }
        }

        private void RenderModularStatsCards(UnitTemplate unit, int maxUltimatePoints)
        {
            if (_modularStatsGridRoot == null)
            {
                return;
            }

            UpdateStatBarCard(_hpStatCard, unit.MaxHp, 240f, "基线 240");
            UpdateStatBarCard(_atkStatCard, unit.Attack, 45f, "基线 45");
            UpdateStatBarCard(_defStatCard, unit.Defense, 24f, "基线 24");
            UpdateStatBarCard(_spdStatCard, unit.Speed, 20f, unit.Speed >= 14 ? "先手高速" : (unit.Speed >= 10 ? "标准节奏" : "稳健后手"));

            if (_starLawCardValueText != null)
            {
                _starLawCardValueText.text = $"<b>{maxUltimatePoints}</b> <size=18><color=#94A3B8>格</color></size>";
            }

            int clampedPips = Mathf.Clamp(maxUltimatePoints, 0, _starLawPipImages.Count);
            for (int i = 0; i < _starLawPipImages.Count; i++)
            {
                Image pip = _starLawPipImages[i];
                if (pip == null)
                {
                    continue;
                }

                bool active = i < clampedPips;
                pip.color = active ? AmberAccent : BarTrackBg;
                Outline pipOutline = pip.GetComponent<Outline>();
                if (pipOutline != null)
                {
                    pipOutline.effectColor = active ? CyanAccent : TacticalUiTheme.SlateBorder;
                }
            }

            double defaultCrit = CharacterBase.GetDefaultCritRate(unit.RoleType);
            double defaultCritResist = CharacterBase.GetDefaultCritResist(unit.RoleType);
            double defaultBlock = CharacterBase.GetDefaultBlockRate(unit.RoleType);
            double defaultPierce = CharacterBase.GetDefaultPierceRate(unit.RoleType);

            double resolvedCrit = unit.CritRate ?? defaultCrit;
            double resolvedCritResist = unit.CritResist ?? defaultCritResist;
            double resolvedBlock = unit.BlockRate ?? defaultBlock;
            double resolvedPierce = unit.PierceRate ?? defaultPierce;

            UpdateRateBadge(_critRateBadge, resolvedCrit, unit.CritRate.HasValue && Math.Abs(resolvedCrit - defaultCrit) > 0.0001);
            UpdateRateBadge(_critResistBadge, resolvedCritResist, unit.CritResist.HasValue && Math.Abs(resolvedCritResist - defaultCritResist) > 0.0001);
            UpdateRateBadge(_blockRateBadge, resolvedBlock, unit.BlockRate.HasValue && Math.Abs(resolvedBlock - defaultBlock) > 0.0001);
            UpdateRateBadge(_pierceRateBadge, resolvedPierce, unit.PierceRate.HasValue && Math.Abs(resolvedPierce - defaultPierce) > 0.0001);
        }

        private static void UpdateStatBarCard(StatBarCardBinding card, int value, float maxReference, string subLabel)
        {
            if (card == null)
            {
                return;
            }

            if (card.ValueText != null)
            {
                card.ValueText.text = $"<b>{value}</b>";
            }

            if (card.SubText != null)
            {
                card.SubText.text = subLabel ?? string.Empty;
            }

            if (card.BarFillRect != null)
            {
                float ratio = maxReference > 0f ? Mathf.Clamp01(value / maxReference) : 0f;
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
                badge.NoteText.color = isOverridden ? CyanAccent : TacticalUiTheme.TextMuted;
            }

            if (badge.Border != null)
            {
                badge.Border.effectColor = isOverridden
                    ? new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.70f)
                    : TacticalUiTheme.SlateBorder;
            }
        }

        private void RenderSpecialStatsTab(UnitTemplate unit, CharacterProfile profile, ElementType element)
        {
            if (_specialElementCardText != null)
            {
                string elementName = ElementTypeUtility.FormatDisplayName(element);
                string elementHex = GetElementColorHex(element);
                string attachMode = element == ElementType.None
                    ? "无元素相态（纯物理/星阵直伤）"
                    : (element.IsDirectlyAttachable()
                        ? "可直接附着型（先手铺底触发【共振】反应）"
                        : "干涉触发型（攻击携带以引爆既有附着）");

                string raw =
                    $"<color=#22D3EE><b>> 元素相态 // ELEMENT</b></color>\n"
                    + $"相态属性：<color={elementHex}><b>{elementName}</b></color>\n"
                    + $"作用机制：{attachMode}\n"
                    + $"关联体系：【七元法则】 / 【共振】";
                _specialElementCardText.text = FormatKeywordRichText(raw, _keywordParser);
            }

            if (_specialPassiveCardText != null)
            {
                string passiveName = ResolvePassiveDisplayName(unit, profile);
                string passiveDesc = ResolvePassiveDescription(unit, profile);
                string raw =
                    $"<color=#F59E0B><b>> 职业与固有被动 // PASSIVE</b></color>\n"
                    + $"<b>{passiveName}</b>\n"
                    + $"{passiveDesc}";
                _specialPassiveCardText.text = FormatKeywordRichText(raw, _keywordParser);
            }
        }

        private void RenderDossierTab(
            UnitTemplate unit,
            CharacterProfile profile,
            RarityTier rarity,
            ElementType element,
            string roleName,
            int maxUltimatePoints)
        {
            if (_dossierHeaderText != null)
            {
                _dossierHeaderText.text =
                    $"<color=#22D3EE><size=15>STAR-ARCHIVE // 序列档案</size></color>\n"
                    + $"<b>{profile.DisplayName}</b>  <color=#94A3B8>UNIT-ID: {unit.UnitId}</color>";
            }

            if (_dossierMetaText != null)
            {
                string elementName = ElementTypeUtility.FormatDisplayName(element);
                string metaRaw =
                    $"序列代号：{unit.UnitId}    |    编队职能：{profile.Title}（{roleName}）\n"
                    + $"星级评定：{RarityTierUtility.FormatLabel(rarity)}    |    相态谱系：{elementName}（【七元法则】）\n"
                    + $"固有【星律】：{maxUltimatePoints} 格    |    同步能源：【星频】 / 防护壁垒：【星御】";
                _dossierMetaText.text = FormatKeywordRichText(metaRaw, _keywordParser);
            }

            if (_dossierArchiveBodyText != null)
            {
                string bodyRaw =
                    "<color=#F59E0B><b>> 观测记录 // DOSSIER LOG</b></color>\n"
                    + $"目标个体「{profile.DisplayName}」已登记入九宫星阵编队序列。"
                    + "实战中通过积攒【星频】抵达固有【星律】阈值，可触发高维【共振】并展开终极战术投影。\n\n"
                    + "<color=#94A3B8>[ 完整背景故事与星域观测档案解密中 // 待 T26 剧情文案接入 ]</color>";
                _dossierArchiveBodyText.text = FormatKeywordRichText(bodyRaw, _keywordParser);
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

        private static ElementType ResolveEffectiveElement(UnitTemplate unit, CharacterProfile profile)
        {
            if (unit != null && unit.Element != ElementType.None)
            {
                return unit.Element;
            }

            return profile != null ? profile.Element : ElementType.None;
        }

        private static string ResolvePassiveDisplayName(UnitTemplate unit, CharacterProfile profile)
        {
            if (profile != null && !string.IsNullOrWhiteSpace(profile.PassiveName))
            {
                return profile.PassiveName;
            }

            return CharacterProfileCatalog.GetRolePassiveName(unit.RoleType);
        }

        private static string ResolvePassiveDescription(UnitTemplate unit, CharacterProfile profile)
        {
            if (profile != null
                && !string.IsNullOrWhiteSpace(profile.PassiveDescription)
                && !StringComparer.Ordinal.Equals(profile.PassiveDescription, "待实装"))
            {
                return profile.PassiveDescription;
            }

            return CharacterProfileCatalog.GetRolePassiveDescription(unit.RoleType);
        }

        private void RenderEmptyLeftPanel()
        {
            if (displayNameText != null)
            {
                displayNameText.text = string.Empty;
            }

            if (titleText != null)
            {
                titleText.text = string.Empty;
            }

            if (portraitImage != null)
            {
                portraitImage.sprite = null;
                portraitImage.gameObject.SetActive(false);
            }

            if (portraitFallbackNameText != null)
            {
                portraitFallbackNameText.text = string.Empty;
                portraitFallbackNameText.gameObject.SetActive(false);
            }

            if (statsSummaryText != null)
            {
                statsSummaryText.text = string.Empty;
            }

            if (basicAttackSlotLabel != null)
            {
                basicAttackSlotLabel.text = string.Empty;
            }

            if (passiveSlotLabel != null)
            {
                passiveSlotLabel.text = string.Empty;
            }

            if (ultimateSlotLabel != null)
            {
                ultimateSlotLabel.text = string.Empty;
            }

            if (_topUnitNameText != null)
            {
                _topUnitNameText.text = string.Empty;
            }

            if (_topMetaTagsText != null)
            {
                _topMetaTagsText.text = string.Empty;
            }

            if (_topCombatRatingText != null)
            {
                _topCombatRatingText.text = string.Empty;
            }

            if (_topStarLawBadgeText != null)
            {
                _topStarLawBadgeText.text = string.Empty;
            }

            if (_infoRoleSummaryText != null)
            {
                _infoRoleSummaryText.text = string.Empty;
            }

            ClearInfoCustomKeywordCards();

            if (_specialElementCardText != null)
            {
                _specialElementCardText.text = string.Empty;
            }

            if (_specialPassiveCardText != null)
            {
                _specialPassiveCardText.text = string.Empty;
            }

            if (_dossierHeaderText != null)
            {
                _dossierHeaderText.text = string.Empty;
            }

            if (_dossierMetaText != null)
            {
                _dossierMetaText.text = string.Empty;
            }

            if (_dossierArchiveBodyText != null)
            {
                _dossierArchiveBodyText.text = string.Empty;
            }

            if (_ultimateSlotCostBadgeText != null)
            {
                _ultimateSlotCostBadgeText.text = string.Empty;
            }
        }

        private void RebuildRosterItems()
        {
            ClearSpawnedRosterItems();

            RectTransform parent = rosterContentRoot != null
                ? rosterContentRoot
                : (rosterScrollRect != null ? rosterScrollRect.content : null);

            if (parent == null)
            {
                return;
            }

            for (int i = 0; i < _roster.Count; i++)
            {
                UnitTemplate unit = _roster[i];
                CharacterProfile profile = CharacterProfileCatalog.Default.Resolve(unit.UnitId, unit.RoleType, TeamSide.Player);
                RosterItemBinding item = CreateRosterItem(parent, unit, profile);
                if (item != null)
                {
                    _spawnedItems.Add(item);
                }
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(parent);
        }

        private RosterItemBinding CreateRosterItem(RectTransform parent, UnitTemplate unit, CharacterProfile profile)
        {
            Button itemButton;
            if (rosterItemTemplate != null)
            {
                itemButton = Instantiate(rosterItemTemplate, parent);
                itemButton.gameObject.SetActive(true);
            }
            else
            {
                var itemGo = new GameObject($"RosterItem_{unit.UnitId}", typeof(RectTransform), typeof(Image), typeof(Button));
                itemGo.transform.SetParent(parent, false);
                itemButton = itemGo.GetComponent<Button>();

                var textGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
                textGo.transform.SetParent(itemGo.transform, false);
                RectTransform textRect = textGo.GetComponent<RectTransform>();
                textRect.anchorMin = Vector2.zero;
                textRect.anchorMax = Vector2.one;
                textRect.offsetMin = new Vector2(8f, 8f);
                textRect.offsetMax = new Vector2(-8f, -8f);
                TextMeshProUGUI tmp = textGo.GetComponent<TextMeshProUGUI>();
                tmp.alignment = TextAlignmentOptions.Center;
                tmp.fontSize = 20f;
            }

            Image portraitImg = FindChildPortraitImage(itemButton);
            TMP_Text labelText = itemButton.GetComponentInChildren<TMP_Text>(true);
            Image borderImg = itemButton.GetComponent<Image>();

            Sprite portrait = ResolveAvatarSprite(unit.UnitId);
            bool hasPortrait = portrait != null && portraitImg != null;

            if (portraitImg != null)
            {
                portraitImg.preserveAspect = true;
                portraitImg.sprite = portrait;
                portraitImg.gameObject.SetActive(hasPortrait);
            }

            if (labelText != null)
            {
                RarityTier rarity = ResolveEffectiveRarity(unit, profile);
                labelText.text = $"{profile.DisplayName}\n{RarityTierUtility.FormatBracketTag(rarity)}";
                labelText.gameObject.SetActive(!hasPortrait);
            }

            string capturedUnitId = unit.UnitId;
            itemButton.onClick.RemoveAllListeners();
            itemButton.onClick.AddListener(() => SelectUnit(capturedUnitId));

            return new RosterItemBinding
            {
                Root = itemButton.gameObject,
                Button = itemButton,
                PortraitImage = portraitImg,
                LabelText = labelText,
                BorderImage = borderImg,
                UnitId = capturedUnitId
            };
        }

        private static Image FindChildPortraitImage(Button button)
        {
            if (button == null)
            {
                return null;
            }

            Image[] images = button.GetComponentsInChildren<Image>(true);
            for (int i = 0; i < images.Length; i++)
            {
                Image img = images[i];
                if (img != null && img.gameObject != button.gameObject)
                {
                    return img;
                }
            }

            return null;
        }

        private void RefreshRosterItemSelectionVisuals()
        {
            for (int i = 0; i < _spawnedItems.Count; i++)
            {
                RosterItemBinding item = _spawnedItems[i];
                if (item == null)
                {
                    continue;
                }

                bool isSelected = StringComparer.Ordinal.Equals(item.UnitId, _selectedUnitId);
                if (item.BorderImage != null)
                {
                    item.BorderImage.color = isSelected ? itemSelectedBorderColor : itemNormalBorderColor;
                }

                if (item.LabelText != null && item.LabelText.gameObject.activeSelf)
                {
                    UnitTemplate unit = FindUnit(item.UnitId);
                    if (unit != null)
                    {
                        CharacterProfile profile = CharacterProfileCatalog.Default.Resolve(unit.UnitId, unit.RoleType, TeamSide.Player);
                        RarityTier rarity = ResolveEffectiveRarity(unit, profile);
                        string prefix = isSelected ? "> " : string.Empty;
                        item.LabelText.text = $"{prefix}{profile.DisplayName}\n{RarityTierUtility.FormatBracketTag(rarity)}";
                    }
                }
            }
        }

        private void ClearSpawnedRosterItems()
        {
            for (int i = 0; i < _spawnedItems.Count; i++)
            {
                RosterItemBinding item = _spawnedItems[i];
                if (item != null && item.Button != null)
                {
                    item.Button.onClick.RemoveAllListeners();
                }

                if (item != null && item.Root != null)
                {
                    DestroyObjectSafe(item.Root);
                }
            }

            _spawnedItems.Clear();
        }
    }
}
