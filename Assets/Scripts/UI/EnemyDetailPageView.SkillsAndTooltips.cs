using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using StarGrid.Core.Character;
using StarGrid.Core.Keywords;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.UI
{
    public sealed partial class EnemyDetailPageView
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
                Vector2 pos = eventData != null ? eventData.position : Vector2.zero;
                _onEnter?.Invoke(_kind, pos);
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
        /// 隐藏本页面触发的所有悬停浮窗（技能槽浮窗 + 概念词条浮卡 + 兜底技能卡），并重置链接悬停状态。
        /// </summary>
        public void HideAllHoverPopups()
        {
            HideSkillSlotTooltip();
            HideConceptKeywordTooltip();
            ResetLinkHoverRelays();
        }

        /// <summary>
        /// 触发指定技能槽的悬停说明（优先使用共享 UnitHoverTooltipView，缺失时自动降级到运行时 KeywordTooltipCardView）。
        /// </summary>
        public void ShowSkillSlotTooltip(SkillSlotKind kind, Vector2 screenPosition)
        {
            UnitPlacementInfo enemy = FindEnemyById(_selectedUnitId);
            if (enemy == null)
            {
                return;
            }

            CharacterProfile profile = ResolveProfile(enemy);
            string skillTitle;
            string skillDescription;
            IReadOnlyList<CharacterCustomKeyword> customKeywords;

            switch (kind)
            {
                case SkillSlotKind.BasicAttack:
                    skillTitle = $"普攻 · {profile.BasicAttackName}";
                    skillDescription = AppendMultiplierIfUseful(profile.BasicAttackDescription, profile.BasicAttackMultiplier);
                    customKeywords = CharacterCustomKeyword.ExtractReferencedFromTexts(
                        profile.CustomKeywords,
                        profile.BasicAttackDescription,
                        profile.BasicAttackName);
                    break;

                case SkillSlotKind.Passive:
                    string passiveName = ResolvePassiveDisplayName(enemy, profile);
                    string passiveDesc = ResolvePassiveDescription(enemy, profile);
                    skillTitle = $"被动 · {passiveName}";
                    skillDescription = passiveDesc;
                    customKeywords = CharacterCustomKeyword.ExtractReferencedFromTexts(
                        profile.CustomKeywords,
                        passiveDesc,
                        passiveName);
                    break;

                default:
                    skillTitle = $"大招 · {profile.UltimateName}（【星律】{enemy.MaxUltimatePoints}）";
                    skillDescription = AppendMultiplierIfUseful(profile.UltimateDescription, profile.UltimateMultiplier);
                    customKeywords = CharacterCustomKeyword.ExtractReferencedFromTexts(
                        profile.CustomKeywords,
                        profile.UltimateDescription,
                        profile.UltimateName);
                    break;
            }

            HideConceptKeywordTooltip();
            _activeSkillSlotKind = kind;

            if (hoverTooltipView != null)
            {
                hoverTooltipView.ShowSkillSlot(
                    skillTitle,
                    skillDescription,
                    screenPosition,
                    _keywordParser,
                    customKeywords);
                return;
            }

            // 兜底：无外部 UnitHoverTooltipView 时使用 KeywordTooltipCardView.CreateRuntimeFallbackCard 展示完整技能说明
            KeywordTooltipCardView fallbackCard = ResolveOrCreateSkillFallbackCard();
            if (fallbackCard != null)
            {
                string safeName = SanitizeCustomKeywordName(skillTitle);
                string safeDesc = string.IsNullOrWhiteSpace(skillDescription) ? "暂无技能说明。" : skillDescription.Trim();
                var syntheticKeyword = new CharacterCustomKeyword(safeName, safeDesc);
                fallbackCard.BindCustomKeyword(syntheticKeyword, _keywordParser);
                if (fallbackCard.DescriptionText != null)
                {
                    AttachKeywordLinkHoverRelay(fallbackCard.DescriptionText);
                }

                fallbackCard.transform.SetAsLastSibling();
                PositionPopupCard(fallbackCard.transform as RectTransform, screenPosition);
            }
        }

        /// <summary>
        /// 隐藏技能槽悬停浮窗。
        /// </summary>
        public void HideSkillSlotTooltip()
        {
            _activeSkillSlotKind = null;
            hoverTooltipView?.Hide();
            if (_runtimeSkillFallbackCard != null)
            {
                _runtimeSkillFallbackCard.Hide();
            }
        }

        /// <summary>
        /// 显示【星律】【星频】【星御】【七元法则】【共振】或任意已收录词条的动态悬停浮卡。
        /// </summary>
        public void ShowConceptKeywordTooltip(string tokenText, Vector2 screenPosition)
        {
            if (string.IsNullOrWhiteSpace(tokenText))
            {
                HideConceptKeywordTooltip();
                return;
            }

            if (!_keywordParser.TryParseSingleToken(tokenText, out KeywordTextToken parsedToken) || !parsedToken.IsKeyword)
            {
                HideConceptKeywordTooltip();
                return;
            }

            KeywordTooltipCardView card = ResolveOrCreateConceptKeywordCard();
            if (card == null)
            {
                return;
            }

            _activeKeywordTokenText = parsedToken.Text;
            card.SetNonInteractiveTooltipMode(true);
            card.BindToken(parsedToken, _keywordParser);
            card.transform.SetAsLastSibling();
            PositionPopupCard(card.transform as RectTransform, screenPosition);
        }

        /// <summary>
        /// 隐藏概念词条解释浮卡。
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
        /// 每帧离开复检：防止敌人详情页概念词条卡与技能槽浮窗粘屏。
        /// </summary>
        internal void ValidateActiveTooltipsHover(Vector2? pointerScreenPositionOverride = null)
        {
            bool hasConceptPopup = IsConceptKeywordPopupVisible;
            bool hasSharedSkillTooltip = hoverTooltipView != null && hoverTooltipView.IsVisible && _activeSkillSlotKind.HasValue;
            bool hasFallbackSkillTooltip = _runtimeSkillFallbackCard != null && _runtimeSkillFallbackCard.IsVisible && _activeSkillSlotKind.HasValue;
            if (!hasConceptPopup && !hasSharedSkillTooltip && !hasFallbackSkillTooltip)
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

            if ((hasSharedSkillTooltip || hasFallbackSkillTooltip) && hasPointer)
            {
                RectTransform slotRect = ResolveSkillSlotRect(_activeSkillSlotKind.Value);
                bool inSlot = slotRect != null
                    && slotRect.gameObject.activeInHierarchy
                    && IsScreenPointInRect(slotRect, pointerPos);
                bool inTooltip = (hasSharedSkillTooltip && hoverTooltipView.IsScreenPointInsideTooltipAreas(pointerPos))
                    || (hasFallbackSkillTooltip && IsScreenPointInRect(_runtimeSkillFallbackCard.transform as RectTransform, pointerPos));

                if (!inSlot && !inTooltip)
                {
                    HideSkillSlotTooltip();
                    HideConceptKeywordTooltip();
                }
                else if (hasSharedSkillTooltip && hoverTooltipView.IsHoveredKeywordPopupVisible)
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
                    return _basicAttackSlot != null ? _basicAttackSlot.RootRect : null;
                case SkillSlotKind.Passive:
                    return _passiveSlot != null ? _passiveSlot.RootRect : null;
                default:
                    return _ultimateSlot != null ? _ultimateSlot.RootRect : null;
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
            if (hoverTooltipView != null)
            {
                hoverTooltipView.RequestHideFromTrigger();
            }
            else if (_runtimeSkillFallbackCard != null)
            {
                _runtimeSkillFallbackCard.Hide();
            }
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

        private void BuildBottomSkillSlotsBar(RectTransform rightPanel)
        {
            var barGo = new GameObject("BottomSkillSlotsBar", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            barGo.transform.SetParent(rightPanel, false);
            RectTransform barRect = barGo.GetComponent<RectTransform>();
            barRect.anchorMin = new Vector2(0f, 0f);
            barRect.anchorMax = new Vector2(1f, 0f);
            barRect.pivot = new Vector2(0.5f, 0f);
            barRect.offsetMin = new Vector2(20f, 16f);
            barRect.offsetMax = new Vector2(-20f, 138f);

            HorizontalLayoutGroup hlg = barGo.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = 14f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;

            _basicAttackSlot = CreateSkillSlot(
                barGo.transform,
                SkillSlotKind.BasicAttack,
                "普攻 // ATK",
                EnemyCrimsonAccent,
                ElevatedCardBg,
                borderThickness: 1.5f,
                flexWeight: 1.0f);

            _passiveSlot = CreateSkillSlot(
                barGo.transform,
                SkillSlotKind.Passive,
                "被动 // PSV",
                EnemyOrangeAccent,
                ElevatedCardBg,
                borderThickness: 1.5f,
                flexWeight: 1.0f);

            _ultimateSlot = CreateSkillSlot(
                barGo.transform,
                SkillSlotKind.Ultimate,
                "大招 // ULT",
                EnemyAmberAccent,
                new Color(0.169f, 0.094f, 0.047f, 0.97f),
                borderThickness: 2.4f,
                flexWeight: 1.25f);
        }

        private SkillSlotBinding CreateSkillSlot(
            Transform parent,
            SkillSlotKind kind,
            string cornerBadge,
            Color accentColor,
            Color fillColor,
            float borderThickness,
            float flexWeight)
        {
            Image slotBg = TacticalUiTheme.CreatePanel(
                $"SkillSlot_{kind}",
                parent,
                fillColor,
                new Color(accentColor.r, accentColor.g, accentColor.b, 0.80f),
                borderThickness,
                raycastTarget: true);
            LayoutElement le = slotBg.gameObject.AddComponent<LayoutElement>();
            le.flexibleWidth = flexWeight;

            // 顶部高亮细条
            var topBar = new GameObject("TopAccentBar", typeof(RectTransform), typeof(Image));
            topBar.transform.SetParent(slotBg.transform, false);
            RectTransform tbRect = topBar.GetComponent<RectTransform>();
            tbRect.anchorMin = new Vector2(0f, 1f);
            tbRect.anchorMax = new Vector2(1f, 1f);
            tbRect.pivot = new Vector2(0.5f, 1f);
            tbRect.offsetMin = new Vector2(0f, -4f);
            tbRect.offsetMax = Vector2.zero;
            Image tbImg = topBar.GetComponent<Image>();
            tbImg.color = accentColor;
            tbImg.raycastTarget = false;

            TextMeshProUGUI cornerTxt = TacticalUiTheme.CreateText(
                "CornerBadge",
                slotBg.transform,
                fontSourceText,
                14f,
                accentColor,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            RectTransform cRect = cornerTxt.rectTransform;
            cRect.anchorMin = new Vector2(0f, 0.68f);
            cRect.anchorMax = new Vector2(0.58f, 1f);
            cRect.offsetMin = new Vector2(14f, 0f);
            cRect.offsetMax = new Vector2(0f, -8f);
            cornerTxt.text = cornerBadge;

            TextMeshProUGUI subBadge = TacticalUiTheme.CreateText(
                "SubBadge",
                slotBg.transform,
                fontSourceText,
                14f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Right,
                richText: true,
                wrap: false);
            RectTransform sbRect = subBadge.rectTransform;
            sbRect.anchorMin = new Vector2(0.50f, 0.68f);
            sbRect.anchorMax = new Vector2(1f, 1f);
            sbRect.offsetMin = new Vector2(0f, 0f);
            sbRect.offsetMax = new Vector2(-14f, -8f);
            subBadge.text = "悬停查看详情";

            TextMeshProUGUI nameTxt = TacticalUiTheme.CreateText(
                "SkillName",
                slotBg.transform,
                fontSourceText,
                21f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                richText: true,
                wrap: true);
            RectTransform nRect = nameTxt.rectTransform;
            nRect.anchorMin = new Vector2(0f, 0f);
            nRect.anchorMax = new Vector2(1f, 0.68f);
            nRect.offsetMin = new Vector2(14f, 10f);
            nRect.offsetMax = new Vector2(-14f, 0f);
            nameTxt.enableAutoSizing = true;
            nameTxt.fontSizeMin = 15f;
            nameTxt.fontSizeMax = 21f;

            SkillSlotHoverRelay relay = slotBg.gameObject.AddComponent<SkillSlotHoverRelay>();
            relay.Bind(kind, HandleSkillSlotPointerEnter, HandleSkillSlotPointerExit);

            return new SkillSlotBinding
            {
                Kind = kind,
                RootRect = slotBg.rectTransform,
                NameText = nameTxt,
                SubBadgeText = subBadge
            };
        }

        private void RenderBottomSkillSlots(UnitPlacementInfo enemy, CharacterProfile profile)
        {
            if (_basicAttackSlot != null && _basicAttackSlot.NameText != null)
            {
                _basicAttackSlot.NameText.text = $"<b>{profile.BasicAttackName}</b>";
                if (_basicAttackSlot.SubBadgeText != null)
                {
                    _basicAttackSlot.SubBadgeText.text = $"倍率 {FormatMultiplierPercent(profile.BasicAttackMultiplier)}";
                }
            }

            if (_passiveSlot != null && _passiveSlot.NameText != null)
            {
                _passiveSlot.NameText.text = $"<b>{ResolvePassiveDisplayName(enemy, profile)}</b>";
                if (_passiveSlot.SubBadgeText != null)
                {
                    _passiveSlot.SubBadgeText.text = "固有生效";
                }
            }

            if (_ultimateSlot != null && _ultimateSlot.NameText != null)
            {
                _ultimateSlot.NameText.text = $"<b>{profile.UltimateName}</b>";
                if (_ultimateSlot.SubBadgeText != null)
                {
                    _ultimateSlot.SubBadgeText.text = $"<color=#F59E0B>星律 {enemy.MaxUltimatePoints} 格</color>";
                }
            }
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
                Transform parent = ResolvePopupParent();
                _runtimeConceptKeywordCard = KeywordTooltipCardView.CreateRuntimeFallbackCard(
                    parent,
                    fontSourceText,
                    "EnemyDetailKeywordPopup_Runtime");
                _runtimeConceptKeywordCard.SetNonInteractiveTooltipMode(true);
            }

            return _runtimeConceptKeywordCard;
        }

        private KeywordTooltipCardView ResolveOrCreateSkillFallbackCard()
        {
            if (_runtimeSkillFallbackCard == null)
            {
                Transform parent = ResolvePopupParent();
                _runtimeSkillFallbackCard = KeywordTooltipCardView.CreateRuntimeFallbackCard(
                    parent,
                    fontSourceText,
                    "EnemyDetailSkillPopup_Runtime");
                if (_runtimeSkillFallbackCard.DescriptionText != null)
                {
                    AttachKeywordLinkHoverRelay(_runtimeSkillFallbackCard.DescriptionText);
                }
            }

            return _runtimeSkillFallbackCard;
        }

        private static string SanitizeCustomKeywordName(string rawTitle)
        {
            if (string.IsNullOrWhiteSpace(rawTitle))
            {
                return "技能详情";
            }

            var sb = new StringBuilder(rawTitle.Length);
            for (int i = 0; i < rawTitle.Length; i++)
            {
                char ch = rawTitle[i];
                if (ch == '【' || ch == '】' || ch == '[' || ch == ']'
                    || ch == '(' || ch == ')' || ch == '（' || ch == '）'
                    || ch == (char)0x25B6)
                {
                    sb.Append(' ');
                }
                else
                {
                    sb.Append(ch);
                }
            }

            string cleaned = sb.ToString().Trim();
            return cleaned.Length > 0 ? cleaned : "技能详情";
        }

        private Transform ResolvePopupParent()
        {
            Canvas parentCanvas = GetComponentInParent<Canvas>();
            Canvas rootCanvas = parentCanvas != null ? parentCanvas.rootCanvas : null;
            return rootCanvas != null ? rootCanvas.transform : transform;
        }

        private void PositionPopupCard(RectTransform cardRect, Vector2 screenPosition)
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

        private static string FormatKeywordRichText(
            string rawText,
            KeywordTextParser parser,
            IReadOnlyList<CharacterCustomKeyword> customKeywords = null)
        {
            if (string.IsNullOrEmpty(rawText))
            {
                return string.Empty;
            }

            KeywordParseResult parsed = parser.Parse(rawText);
            return KeywordTooltipCardView.FormatRichText(parsed, customKeywords, includeLinks: true);
        }

        private static string FormatMultiplierPercent(double multiplier)
        {
            if (double.IsNaN(multiplier) || double.IsInfinity(multiplier) || multiplier <= 0.0)
            {
                return "100%";
            }

            double rounded = Math.Round(multiplier * 100.0, 0, MidpointRounding.AwayFromZero);
            return $"{rounded.ToString("0", CultureInfo.InvariantCulture)}%";
        }

        private static string AppendMultiplierIfUseful(string description, double multiplier)
        {
            string desc = description ?? string.Empty;
            if (multiplier > 0.0 && Math.Abs(multiplier - 1.0) > 0.001 && desc.IndexOf('%') < 0)
            {
                return $"{desc}（技能倍率 {FormatMultiplierPercent(multiplier)}）";
            }

            return desc;
        }
    }
}
