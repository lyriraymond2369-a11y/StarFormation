using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Draft;
using StarGrid.Core.Keywords;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.UI
{
    public sealed partial class CharacterInfoPageView
    {
        private sealed class SkillSlotHoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            private SkillSlotKind _kind;
            private Action<SkillSlotKind, Vector2> _onEnter;
            private Action<SkillSlotKind> _onExit;

            public void Bind(
                SkillSlotKind kind,
                Action<SkillSlotKind, Vector2> onEnter,
                Action<SkillSlotKind> onExit)
            {
                _kind = kind;
                _onEnter = onEnter;
                _onExit = onExit;
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                Vector2 position = eventData != null ? eventData.position : Vector2.zero;
                _onEnter?.Invoke(_kind, position);
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                _onExit?.Invoke(_kind);
            }
        }

        private sealed class KeywordLinkHoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerMoveHandler, IPointerExitHandler, IPointerClickHandler
        {
            private TMP_Text _targetText;
            private Func<KeywordCatalog> _catalogProvider;
            private Action<TMP_Text, Action, string, Vector2> _onLinkHovered;
            private Action _onLinkExited;
            private string _currentTokenText;

            public void Bind(
                TMP_Text targetText,
                Func<KeywordCatalog> catalogProvider,
                Action<TMP_Text, Action, string, Vector2> onLinkHovered,
                Action onLinkExited)
            {
                _targetText = targetText;
                _catalogProvider = catalogProvider;
                _onLinkHovered = onLinkHovered;
                _onLinkExited = onLinkExited;
            }

            public void ResetState()
            {
                _currentTokenText = null;
            }

            public void ResetStateSilent()
            {
                _currentTokenText = null;
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                EvaluatePointer(eventData, forceInvoke: false);
            }

            public void OnPointerMove(PointerEventData eventData)
            {
                EvaluatePointer(eventData, forceInvoke: false);
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                EvaluatePointer(eventData, forceInvoke: true);
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                ClearHoveredLinkIfNeeded();
            }

            private void EvaluatePointer(PointerEventData eventData, bool forceInvoke)
            {
                if (_targetText == null || eventData == null || !_targetText.gameObject.activeInHierarchy)
                {
                    return;
                }

                string rawText = _targetText.text;
                if (string.IsNullOrEmpty(rawText) || rawText.IndexOf("<link=", StringComparison.Ordinal) < 0)
                {
                    ClearHoveredLinkIfNeeded();
                    return;
                }

                if (_targetText.textInfo == null || _targetText.textInfo.linkCount == 0 || _targetText.havePropertiesChanged)
                {
                    _targetText.ForceMeshUpdate();
                }

                if (_targetText.textInfo == null || _targetText.textInfo.linkCount == 0)
                {
                    ClearHoveredLinkIfNeeded();
                    return;
                }

                Canvas canvas = _targetText.canvas;
                Canvas rootCanvas = canvas != null ? canvas.rootCanvas : null;
                Camera cam = rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                    ? (eventData.enterEventCamera != null
                        ? eventData.enterEventCamera
                        : (eventData.pressEventCamera != null ? eventData.pressEventCamera : rootCanvas.worldCamera))
                    : null;

                int linkIndex = TMP_TextUtilities.FindIntersectingLink(_targetText, eventData.position, cam);
                if (linkIndex >= 0 && linkIndex < _targetText.textInfo.linkCount)
                {
                    TMP_LinkInfo linkInfo = _targetText.textInfo.linkInfo[linkIndex];
                    string linkId = linkInfo.GetLinkID();
                    KeywordCatalog catalog = _catalogProvider != null ? _catalogProvider() : KeywordCatalog.Default;
                    if (KeywordTooltipCardView.TryParseKeywordLinkId(linkId, catalog, out string tokenText))
                    {
                        if (forceInvoke || !StringComparer.Ordinal.Equals(_currentTokenText, tokenText))
                        {
                            _currentTokenText = tokenText;
                            _onLinkHovered?.Invoke(_targetText, ResetStateSilent, tokenText, eventData.position);
                        }

                        return;
                    }
                }

                ClearHoveredLinkIfNeeded();
            }

            private void ClearHoveredLinkIfNeeded()
            {
                if (_currentTokenText != null)
                {
                    _currentTokenText = null;
                    _onLinkExited?.Invoke();
                }
            }
        }

        /// <summary>
        /// 主动触发指定技能槽悬停显示（同时供指针事件与测试调用）。
        /// </summary>
        public void ShowSkillSlotTooltip(SkillSlotKind kind, Vector2 screenPosition)
        {
            HideConceptKeywordTooltip();

            if (hoverTooltipView == null)
            {
                return;
            }

            UnitTemplate unit = FindUnit(_selectedUnitId);
            if (unit == null)
            {
                return;
            }

            CharacterProfile profile = CharacterProfileCatalog.Default.Resolve(unit.UnitId, unit.RoleType, TeamSide.Player);
            string slotTitle;
            string slotDescription;

            switch (kind)
            {
                case SkillSlotKind.BasicAttack:
                    slotTitle = $"> 普攻：{profile.BasicAttackName}";
                    slotDescription = $"{CharacterProfile.FormatMultiplierLine(profile.BasicAttackMultiplier)}\n{profile.BasicAttackDescription}";
                    break;

                case SkillSlotKind.Passive:
                    string passiveName = ResolvePassiveDisplayName(unit, profile);
                    string passiveDesc = ResolvePassiveDescription(unit, profile);
                    slotTitle = $"> 被动：{passiveName}";
                    slotDescription = passiveDesc;
                    break;

                default:
                    slotTitle = $"> 大招：{profile.UltimateName}";
                    bool isUltimateImplemented = UnitHoverTooltipView.IsUltimateImplemented(profile);
                    string rawUltimateDesc = isUltimateImplemented
                        || (!string.IsNullOrWhiteSpace(profile.UltimateDescription)
                            && profile.UltimateDescription.IndexOf("待实装", StringComparison.Ordinal) >= 0)
                        ? profile.UltimateDescription
                        : $"{profile.UltimateDescription}（大招·待实装）";
                    slotDescription = $"{CharacterProfile.FormatMultiplierLine(profile.UltimateMultiplier)}\n{rawUltimateDesc}";
                    break;
            }

            _activeSkillSlotKind = kind;
            hoverTooltipView.ShowSkillSlot(
                slotTitle,
                slotDescription,
                screenPosition,
                _keywordParser,
                profile.CustomKeywords);
        }

        /// <summary>
        /// 弹出概念/通用词条悬停说明浮卡（支持【星律】/【星频】/【星御】/【七元法则】/【共振】及全量 KeywordCatalog 词条）。
        /// </summary>
        public bool ShowConceptKeywordTooltip(string tokenText, Vector2 screenPosition)
        {
            if (string.IsNullOrWhiteSpace(tokenText))
            {
                HideConceptKeywordTooltip();
                return false;
            }

            if (!_keywordParser.TryParseSingleToken(tokenText, out KeywordTextToken token) || !token.IsKeyword)
            {
                HideConceptKeywordTooltip();
                return false;
            }

            KeywordTooltipCardView card = ResolveOrCreateConceptKeywordCard();
            if (card == null)
            {
                return false;
            }

            _activeKeywordTokenText = token.Text;
            card.SetNonInteractiveTooltipMode(true);
            card.BindToken(token, _keywordParser);
            RectTransform cardRect = card.transform as RectTransform;
            if (cardRect != null)
            {
                cardRect.SetAsLastSibling();
                if (cardRect.gameObject.activeInHierarchy)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(cardRect);
                }

                PositionConceptKeywordCard(cardRect, screenPosition);
            }

            return true;
        }

        /// <summary>
        /// 隐藏角色信息页内的概念词条悬停浮卡。
        /// </summary>
        public void HideConceptKeywordTooltip()
        {
            Action resetSource = _activeKeywordLinkResetSilent;
            _activeKeywordLinkHost = null;
            _activeKeywordLinkViewport = null;
            _activeKeywordLinkResetSilent = null;
            _activeKeywordTokenText = null;
            resetSource?.Invoke();

            KeywordTooltipCardView card = ResolveExistingConceptKeywordCard();
            if (card != null)
            {
                card.Hide();
            }
        }

        /// <summary>
        /// 将包含 【词条名】 的文本转为带可交互 &lt;link&gt; 的 TMP 富文本（默认使用 KeywordCatalog.Default）。
        /// </summary>
        public static string FormatKeywordRichText(string rawText, KeywordTextParser parser = null)
        {
            if (string.IsNullOrEmpty(rawText))
            {
                return string.Empty;
            }

            KeywordTextParser effectiveParser = parser ?? new KeywordTextParser(KeywordCatalog.Default);
            KeywordParseResult parsed = effectiveParser.Parse(rawText, 0);
            return KeywordTooltipCardView.FormatRichText(parsed, includeLinks: true);
        }

        /// <summary>
        /// 按单位基础四维、二级战斗率与【星律】上限计算展示用综合评分（纯确定性表现值）。
        /// </summary>
        public static int CalculateCombatRating(UnitTemplate unit)
        {
            if (unit == null)
            {
                return 0;
            }

            double critRate = unit.CritRate ?? CharacterBase.GetDefaultCritRate(unit.RoleType);
            double critResist = unit.CritResist ?? CharacterBase.GetDefaultCritResist(unit.RoleType);
            double blockRate = unit.BlockRate ?? CharacterBase.GetDefaultBlockRate(unit.RoleType);
            double pierceRate = unit.PierceRate ?? CharacterBase.GetDefaultPierceRate(unit.RoleType);
            int starLaw = unit.MaxUltimatePoints ?? CharacterBase.GetDefaultMaxUltimatePoints(unit.RoleType);

            double score = unit.MaxHp * 2.2
                + unit.Attack * 18.0
                + unit.Defense * 22.0
                + unit.Speed * 16.0
                + (critRate + critResist + blockRate + pierceRate) * 420.0
                + Math.Max(1, 9 - starLaw) * 24.0;
            return Math.Max(0, (int)Math.Round(score, MidpointRounding.AwayFromZero));
        }

        /// <summary>
        /// 提取角色指定技能/被动槽位文案中引用的专有词条（按出现顺序去重，不含全局普通词条）。
        /// </summary>
        public static IReadOnlyList<CharacterCustomKeyword> ExtractSlotCustomKeywords(
            CharacterProfile profile,
            SkillSlotKind kind)
        {
            if (profile == null || profile.CustomKeywords == null || profile.CustomKeywords.Count == 0)
            {
                return Array.Empty<CharacterCustomKeyword>();
            }

            switch (kind)
            {
                case SkillSlotKind.BasicAttack:
                    return CharacterCustomKeyword.ExtractReferencedFromTexts(
                        profile.CustomKeywords,
                        profile.BasicAttackDescription,
                        profile.BasicAttackName);

                case SkillSlotKind.Passive:
                    return CharacterCustomKeyword.ExtractReferencedFromTexts(
                        profile.CustomKeywords,
                        profile.PassiveDescription,
                        profile.PassiveName);

                default:
                    return CharacterCustomKeyword.ExtractReferencedFromTexts(
                        profile.CustomKeywords,
                        profile.UltimateDescription,
                        profile.UltimateName);
            }
        }

        /// <summary>
        /// 格式化百分比数值（如 0.20 -> "20%"，0.125 -> "12.5%"）。
        /// </summary>
        public static string FormatRatePercent(double rate)
        {
            if (double.IsNaN(rate) || double.IsInfinity(rate) || rate < 0.0)
            {
                return "0%";
            }

            double rounded = Math.Round(rate * 100.0, 1, MidpointRounding.AwayFromZero);
            return $"{rounded.ToString("0.#", CultureInfo.InvariantCulture)}%";
        }

        /// <summary>
        /// 生成左侧「数值视图」的完整摘要文本（含 T14.5 暴击率/防暴率/格挡率/破击率与大招点数上限）。
        /// 保留纯文本返回格式以兼容既有单测断言。
        /// </summary>
        public static string BuildStatsSummaryText(UnitTemplate unit, CharacterProfile profile)
        {
            if (unit == null)
            {
                return string.Empty;
            }

            CharacterProfile effectiveProfile = profile
                ?? CharacterProfileCatalog.Default.Resolve(unit.UnitId, unit.RoleType, TeamSide.Player);
            RarityTier effectiveRarity = ResolveEffectiveRarity(unit, effectiveProfile);
            string roleName = UnitSlotView.FormatRoleShortName(unit.RoleType);
            double resolvedCritRate = unit.CritRate ?? CharacterBase.GetDefaultCritRate(unit.RoleType);
            double resolvedCritResist = unit.CritResist ?? CharacterBase.GetDefaultCritResist(unit.RoleType);
            double resolvedBlockRate = unit.BlockRate ?? CharacterBase.GetDefaultBlockRate(unit.RoleType);
            double resolvedPierceRate = unit.PierceRate ?? CharacterBase.GetDefaultPierceRate(unit.RoleType);
            int maxUltimatePoints = unit.MaxUltimatePoints ?? CharacterBase.GetDefaultMaxUltimatePoints(unit.RoleType);

            string critRate = FormatRatePercent(resolvedCritRate);
            string critResist = FormatRatePercent(resolvedCritResist);
            string blockRate = FormatRatePercent(resolvedBlockRate);
            string pierceRate = FormatRatePercent(resolvedPierceRate);

            return $"定位：{effectiveProfile.Title} ({roleName})\n"
                + $"星级：{RarityTierUtility.FormatLabel(effectiveRarity)}\n"
                + $"HP：{unit.MaxHp}\n"
                + $"ATK：{unit.Attack}\n"
                + $"DEF：{unit.Defense}\n"
                + $"SPD：{unit.Speed}\n"
                + $"暴击率：{critRate}\n"
                + $"防暴率：{critResist}\n"
                + $"格挡率：{blockRate}\n"
                + $"破击率：{pierceRate}\n"
                + $"【星律】：{maxUltimatePoints}";
        }

        /// <summary>
        /// 隐藏技能槽悬停浮窗。
        /// </summary>
        public void HideSkillSlotTooltip()
        {
            _activeSkillSlotKind = null;
            hoverTooltipView?.Hide();
        }

        /// <summary>
        /// 每帧离开复检：
        /// 1) 概念/二级词条解释卡可见时，若宿主 TMP_Text 失活或鼠标不再命中当前 &lt;link&gt;，当帧立即隐藏并静默重置 Relay；
        /// 2) 技能浮窗可见时，若鼠标既不在触发该浮窗的技能槽上、也不在技能浮窗自身矩形内，当帧立即隐藏技能浮窗及二级词条卡。
        /// </summary>
        internal void ValidateActiveTooltipsHover(Vector2? pointerScreenPositionOverride = null)
        {
            bool hasConceptPopup = IsConceptKeywordPopupVisible;
            bool hasSkillTooltip = hoverTooltipView != null && hoverTooltipView.IsVisible && _activeSkillSlotKind.HasValue;
            if (!hasConceptPopup && !hasSkillTooltip)
            {
                return;
            }

            Vector2 pointerPos = Vector2.zero;
            bool hasPointer = pointerScreenPositionOverride.HasValue;
            if (hasPointer)
            {
                pointerPos = pointerScreenPositionOverride.Value;
            }
            else
            {
                hasPointer = KeywordTooltipCardView.TryGetCurrentPointerScreenPosition(out pointerPos);
            }

            if (hasConceptPopup)
            {
                if (_activeKeywordLinkHost == null || !_activeKeywordLinkHost.gameObject.activeInHierarchy)
                {
                    HideConceptKeywordTooltip();
                }
                else if (hasPointer)
                {
                    string rawText = _activeKeywordLinkHost.text;
                    if (string.IsNullOrEmpty(rawText) || rawText.IndexOf("<link=", StringComparison.Ordinal) < 0)
                    {
                        HideConceptKeywordTooltip();
                    }
                    else
                    {
                        if (_activeKeywordLinkHost.textInfo == null || _activeKeywordLinkHost.textInfo.linkCount == 0)
                        {
                            _activeKeywordLinkHost.ForceMeshUpdate();
                        }

                        if (_activeKeywordLinkHost.textInfo == null || _activeKeywordLinkHost.textInfo.linkCount == 0)
                        {
                            HideConceptKeywordTooltip();
                        }
                        else
                        {
                            Canvas canvas = _activeKeywordLinkHost.canvas;
                            Canvas rootCanvas = canvas != null ? canvas.rootCanvas : null;
                            Camera cam = rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                                ? rootCanvas.worldCamera
                                : null;

                            if (_activeKeywordLinkViewport != null
                                && !RectTransformUtility.RectangleContainsScreenPoint(_activeKeywordLinkViewport, pointerPos, cam))
                            {
                                HideConceptKeywordTooltip();
                            }
                            else
                            {
                                int linkIndex = TMP_TextUtilities.FindIntersectingLink(_activeKeywordLinkHost, pointerPos, cam);
                                if (linkIndex < 0 || linkIndex >= _activeKeywordLinkHost.textInfo.linkCount)
                                {
                                    HideConceptKeywordTooltip();
                                }
                                else
                                {
                                    TMP_LinkInfo linkInfo = _activeKeywordLinkHost.textInfo.linkInfo[linkIndex];
                                    if (!KeywordTooltipCardView.TryParseKeywordLinkId(linkInfo.GetLinkID(), _keywordParser.Catalog, out string tokenText))
                                    {
                                        HideConceptKeywordTooltip();
                                    }
                                    else if (!StringComparer.Ordinal.Equals(_activeKeywordTokenText, tokenText))
                                    {
                                        ShowConceptKeywordTooltip(tokenText, pointerPos);
                                    }
                                }
                            }
                        }
                    }
                }
            }

            if (hasSkillTooltip && hasPointer)
            {
                RectTransform slotRect = ResolveSkillSlotRect(_activeSkillSlotKind.Value);
                bool inSlot = slotRect != null
                    && slotRect.gameObject.activeInHierarchy
                    && IsScreenPointInRect(slotRect, pointerPos);
                bool inTooltip = hoverTooltipView.IsScreenPointInsideTooltipAreas(pointerPos);

                if (!inSlot && !inTooltip)
                {
                    HideSkillSlotTooltip();
                    HideConceptKeywordTooltip();
                }
                else if (hoverTooltipView.IsHoveredKeywordPopupVisible)
                {
                    hoverTooltipView.ValidateActiveHoveredKeywordLink(pointerPos);
                }
            }
        }

        private RectTransform ResolveSkillSlotRect(SkillSlotKind kind)
        {
            switch (kind)
            {
                case SkillSlotKind.BasicAttack:
                    return basicAttackSlot;
                case SkillSlotKind.Passive:
                    return passiveSlot;
                default:
                    return ultimateSlot;
            }
        }

        private static bool IsScreenPointInRect(RectTransform rect, Vector2 screenPoint)
        {
            if (rect == null || !rect.gameObject.activeInHierarchy)
            {
                return false;
            }

            Canvas canvas = rect.GetComponentInParent<Canvas>();
            Canvas rootCanvas = canvas != null ? canvas.rootCanvas : null;
            Camera cam = rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? rootCanvas.worldCamera
                : null;
            return RectTransformUtility.RectangleContainsScreenPoint(rect, screenPoint, cam);
        }

        private void HandleCloseClicked()
        {
            Close();
            CloseRequested?.Invoke();
        }

        private void HandleViewToggleClicked()
        {
            ToggleViewMode();
        }

        private void HandleSkillSlotPointerEnter(SkillSlotKind kind, Vector2 screenPosition)
        {
            if (hoverTooltipView != null && hoverTooltipView.IsHoverLocked(screenPosition))
            {
                return;
            }

            ShowSkillSlotTooltip(kind, screenPosition);
        }

        private void HandleSkillSlotPointerExit(SkillSlotKind kind)
        {
            hoverTooltipView?.RequestHideFromTrigger();
        }

        private void HandleConceptKeywordHovered(
            TMP_Text hostText,
            Action resetSourceSilent,
            string tokenText,
            Vector2 screenPosition)
        {
            if (_activeKeywordLinkResetSilent != null && _activeKeywordLinkResetSilent != resetSourceSilent)
            {
                _activeKeywordLinkResetSilent.Invoke();
            }

            _activeKeywordLinkHost = hostText;
            _activeKeywordLinkResetSilent = resetSourceSilent;
            ScrollRect hostScrollRect = hostText != null ? hostText.GetComponentInParent<ScrollRect>() : null;
            _activeKeywordLinkViewport = hostScrollRect != null ? hostScrollRect.viewport : null;

            ShowConceptKeywordTooltip(tokenText, screenPosition);
        }

        private void HandleConceptKeywordHoverExited()
        {
            HideConceptKeywordTooltip();
        }

        private void AttachKeywordLinkHoverRelay(TMP_Text text)
        {
            if (text == null)
            {
                return;
            }

            text.richText = true;
            text.raycastTarget = true;

            KeywordLinkHoverRelay relay = text.GetComponent<KeywordLinkHoverRelay>();
            if (relay == null)
            {
                relay = text.gameObject.AddComponent<KeywordLinkHoverRelay>();
            }

            relay.Bind(
                text,
                () => _keywordParser.Catalog,
                HandleConceptKeywordHovered,
                HandleConceptKeywordHoverExited);

            if (!_linkHoverRelays.Contains(relay))
            {
                _linkHoverRelays.Add(relay);
            }
        }

        private void ResetLinkHoverRelays()
        {
            for (int i = 0; i < _linkHoverRelays.Count; i++)
            {
                if (_linkHoverRelays[i] != null)
                {
                    _linkHoverRelays[i].ResetState();
                }
            }
        }

        private KeywordTooltipCardView ResolveExistingConceptKeywordCard()
        {
            return conceptKeywordPopupCard != null ? conceptKeywordPopupCard : _runtimeConceptKeywordCard;
        }

        private KeywordTooltipCardView ResolveOrCreateConceptKeywordCard()
        {
            if (conceptKeywordPopupCard != null)
            {
                conceptKeywordPopupCard.SetNonInteractiveTooltipMode(true);
                return conceptKeywordPopupCard;
            }

            if (_runtimeConceptKeywordCard == null)
            {
                Canvas parentCanvas = GetComponentInParent<Canvas>();
                Canvas rootCanvas = parentCanvas != null ? parentCanvas.rootCanvas : null;
                Transform parent = rootCanvas != null
                    ? rootCanvas.transform
                    : (pageRoot != null ? pageRoot.transform : transform);
                TMP_Text fontSource = ResolveFontSource();

                _runtimeConceptKeywordCard = KeywordTooltipCardView.CreateRuntimeFallbackCard(
                    parent,
                    fontSource,
                    "CharacterInfoKeywordPopup_Runtime");
                _runtimeConceptKeywordCard.SetNonInteractiveTooltipMode(true);
            }

            return _runtimeConceptKeywordCard;
        }

        private void PositionConceptKeywordCard(RectTransform cardRect, Vector2 screenPosition)
        {
            if (cardRect == null)
            {
                return;
            }

            Canvas parentCanvas = GetComponentInParent<Canvas>();
            Canvas rootCanvas = parentCanvas != null ? parentCanvas.rootCanvas : null;
            RectTransform parentRect = cardRect.parent as RectTransform;
            if (parentRect == null)
            {
                cardRect.position = screenPosition + new Vector2(20f, -20f);
                return;
            }

            Camera cam = rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? rootCanvas.worldCamera
                : null;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRect, screenPosition, cam, out Vector2 cursorLocal))
            {
                Vector2 halfParent = parentRect.rect.size * 0.5f;
                Vector2 cardSize = cardRect.rect.size;
                if (cardSize.x <= 0f)
                {
                    cardSize.x = KeywordTooltipCardView.DefaultCardWidth;
                }

                if (cardSize.y <= 0f)
                {
                    cardSize.y = KeywordTooltipCardView.DefaultMinCardHeight;
                }

                const float edgePad = 20f;
                const float offsetX = 22f;
                const float offsetY = 18f;

                float desiredLeft = cursorLocal.x + offsetX;
                if (desiredLeft + cardSize.x > halfParent.x - edgePad)
                {
                    desiredLeft = cursorLocal.x - offsetX - cardSize.x;
                }

                float desiredTop = cursorLocal.y - offsetY;
                if (desiredTop - cardSize.y < -halfParent.y + edgePad)
                {
                    desiredTop = cursorLocal.y + offsetY + cardSize.y;
                }

                float minLeft = -halfParent.x + edgePad;
                float maxLeft = halfParent.x - edgePad - cardSize.x;
                if (maxLeft >= minLeft)
                {
                    desiredLeft = Mathf.Clamp(desiredLeft, minLeft, maxLeft);
                }

                float minTop = -halfParent.y + edgePad + cardSize.y;
                float maxTop = halfParent.y - edgePad;
                if (maxTop >= minTop)
                {
                    desiredTop = Mathf.Clamp(desiredTop, minTop, maxTop);
                }

                Vector2 pivot = cardRect.pivot;
                cardRect.anchoredPosition = new Vector2(
                    desiredLeft + cardSize.x * pivot.x,
                    desiredTop - cardSize.y * (1f - pivot.y));
            }
        }
    }
}
