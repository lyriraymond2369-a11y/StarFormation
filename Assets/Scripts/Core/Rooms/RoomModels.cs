using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core.Combat;
using StarGrid.Core.Map;

namespace StarGrid.Core.Rooms
{
    /// <summary>
    /// 房间配置解析或语义校验失败时抛出的纯 C# 异常，包含精确的来源文件与字段路径。
    /// </summary>
    public sealed class RoomDataValidationException : Exception
    {
        public string RawMessage { get; }
        public string FieldPath { get; }
        public string SourceName { get; }

        public RoomDataValidationException(string message, string fieldPath = "$", string sourceName = null)
            : base(FormatMessage(message, fieldPath, sourceName))
        {
            RawMessage = message ?? string.Empty;
            FieldPath = string.IsNullOrWhiteSpace(fieldPath) ? "$" : fieldPath;
            SourceName = sourceName;
        }

        private static string FormatMessage(string message, string fieldPath, string sourceName)
        {
            string sourcePrefix = string.IsNullOrWhiteSpace(sourceName) ? string.Empty : $"[{sourceName}] ";
            string pathSuffix = string.IsNullOrWhiteSpace(fieldPath) ? string.Empty : $" (path: {fieldPath})";
            return $"{sourcePrefix}{message}{pathSuffix}";
        }
    }

    /// <summary>
    /// 事件选项可触发的效果类型。
    /// </summary>
    public enum EventOutcomeKind
    {
        GrantBuff = 0,
        GrantRelic = 1,
        ModifyCurrency = 2,
        HealPercent = 3,
        DamagePercent = 4,
        RedirectToRoom = 5,
        GrantCharacter = 6
    }

    /// <summary>
    /// 房间执行结束后的状态。
    /// </summary>
    public enum RoomOutcomeStatus
    {
        Completed = 0,
        Redirected = 1,
        Skipped = 2,
        Failed = 3
    }

    /// <summary>
    /// 玩家在房间中提交的结算动作类型。
    /// </summary>
    public enum RoomPlayerActionKind
    {
        CompleteCombat = 0,
        SelectEventChoice = 1,
        ClaimReward = 2,
        SkipReward = 3
    }

    /// <summary>
    /// 战斗房间环境规则效果类型（纯 C#，零引擎依赖；未知扩展效果统一降级映射为 Custom）。
    /// </summary>
    public enum RoomRuleEffectKind
    {
        /// <summary>未指定或无效占位。</summary>
        None = 0,

        /// <summary>赋予永久或局内 Buff。</summary>
        GrantBuff = 1,

        /// <summary>赋予遗物。</summary>
        GrantRelic = 2,

        /// <summary>施加护盾或灵盾。</summary>
        ApplyShield = 3,

        /// <summary>施加元素附着。</summary>
        ApplyElementAttachment = 4,

        /// <summary>赋予战斗词条。</summary>
        GrantKeywords = 5,

        /// <summary>按百分比修正攻击力。</summary>
        ModifyAttackPercent = 6,

        /// <summary>按百分比修正所受伤害。</summary>
        ModifyDamageTakenPercent = 7,

        /// <summary>按最大生命百分比回复生命。</summary>
        HealPercent = 8,

        /// <summary>按最大生命百分比造成伤害。</summary>
        DamagePercent = 9,

        /// <summary>召唤或增援敌方单位。</summary>
        SpawnEnemy = 10,

        /// <summary>自定义或未来扩展效果（搭配 rawEffectKind 保留原值不崩溃）。</summary>
        Custom = 11
    }

    /// <summary>
    /// 战斗房间专属规则定义（不可变 DTO，复用 <see cref="CombatTriggerTiming"/> 并支持未知字段防御性透传）。
    /// </summary>
    public sealed class CombatRoomRuleDefinition
    {
        private static readonly IReadOnlyDictionary<string, string> EmptyExtraParams =
            new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal));

        public string RuleId { get; }
        public string DisplayName { get; }
        public string Description { get; }
        public CombatTriggerTiming Trigger { get; }
        public string RawTrigger { get; }
        public string TargetScope { get; }
        public RoomRuleEffectKind EffectKind { get; }
        public string RawEffectKind { get; }
        public double? Value { get; }
        public ElementType Element { get; }
        public IReadOnlyList<string> Keywords { get; }
        public bool IsEnabled { get; }
        public IReadOnlyDictionary<string, string> ExtraParams { get; }

        public CombatRoomRuleDefinition(
            string ruleId,
            string displayName,
            CombatTriggerTiming trigger,
            RoomRuleEffectKind effectKind,
            string description = null,
            string rawTrigger = null,
            string targetScope = null,
            string rawEffectKind = null,
            double? value = null,
            ElementType element = ElementType.None,
            IReadOnlyList<string> keywords = null,
            bool isEnabled = true,
            IReadOnlyDictionary<string, string> extraParams = null)
        {
            if (string.IsNullOrWhiteSpace(ruleId))
            {
                throw new RoomDataValidationException(
                    "Combat room ruleId cannot be null or whitespace.",
                    "ruleId");
            }

            if (string.IsNullOrWhiteSpace(displayName))
            {
                throw new RoomDataValidationException(
                    $"Combat room rule '{ruleId.Trim()}' displayName cannot be null or whitespace.",
                    "displayName");
            }

            if (!Enum.IsDefined(typeof(CombatTriggerTiming), trigger))
            {
                throw new RoomDataValidationException(
                    $"Invalid CombatTriggerTiming '{trigger}' in rule '{ruleId.Trim()}'.",
                    "trigger");
            }

            if (!Enum.IsDefined(typeof(RoomRuleEffectKind), effectKind))
            {
                throw new RoomDataValidationException(
                    $"Invalid RoomRuleEffectKind '{effectKind}' in rule '{ruleId.Trim()}'.",
                    "effectKind");
            }

            if (value.HasValue && (double.IsNaN(value.Value) || double.IsInfinity(value.Value)))
            {
                throw new RoomDataValidationException(
                    $"Combat room rule '{ruleId.Trim()}' value must be a finite number.",
                    "value");
            }

            ElementTypeUtility.Validate(element, nameof(element));

            string[] keywordCopy;
            if (keywords == null || keywords.Count == 0)
            {
                keywordCopy = Array.Empty<string>();
            }
            else
            {
                var list = new List<string>(keywords.Count);
                for (int i = 0; i < keywords.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(keywords[i]))
                    {
                        list.Add(keywords[i].Trim());
                    }
                }

                keywordCopy = list.ToArray();
            }

            IReadOnlyDictionary<string, string> extraCopy;
            if (extraParams == null || extraParams.Count == 0)
            {
                extraCopy = EmptyExtraParams;
            }
            else
            {
                var dict = new Dictionary<string, string>(extraParams.Count, StringComparer.Ordinal);
                foreach (KeyValuePair<string, string> kv in extraParams)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key))
                    {
                        dict[kv.Key.Trim()] = kv.Value ?? string.Empty;
                    }
                }

                extraCopy = dict.Count == 0
                    ? EmptyExtraParams
                    : new ReadOnlyDictionary<string, string>(dict);
            }

            RuleId = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(ruleId.Trim(), "ruleId");
            DisplayName = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(displayName.Trim(), "displayName");
            Description = string.IsNullOrWhiteSpace(description)
                ? string.Empty
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(description.Trim(), "description");
            Trigger = trigger;
            RawTrigger = string.IsNullOrWhiteSpace(rawTrigger)
                ? trigger.ToString()
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(rawTrigger.Trim(), "trigger");
            TargetScope = string.IsNullOrWhiteSpace(targetScope)
                ? string.Empty
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(targetScope.Trim(), "targetScope");
            EffectKind = effectKind;
            RawEffectKind = string.IsNullOrWhiteSpace(rawEffectKind)
                ? effectKind.ToString()
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(rawEffectKind.Trim(), "effectKind");
            Value = value;
            Element = element;
            for (int i = 0; i < keywordCopy.Length; i++)
            {
                RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(keywordCopy[i], $"keywords[{i}]");
            }
            foreach (KeyValuePair<string, string> kv in extraCopy)
            {
                RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(kv.Key, $"extraParams.{kv.Key}");
                RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(kv.Value, $"extraParams.{kv.Key}");
            }
            Keywords = keywordCopy.Length == 0 ? Array.Empty<string>() : Array.AsReadOnly(keywordCopy);
            IsEnabled = isEnabled;
            ExtraParams = extraCopy;
        }
    }

    /// <summary>
    /// 战斗房间单个敌军槽位配置（九宫格列主序索引 0..8）。
    /// </summary>
    public sealed class CombatEnemySlot
    {
        public const int MinSlotIndex = 0;
        public const int MaxSlotIndex = 8;

        public int SlotIndex { get; }
        public string EnemyUnitId { get; }

        public CombatEnemySlot(int slotIndex, string enemyUnitId)
        {
            if (slotIndex < MinSlotIndex || slotIndex > MaxSlotIndex)
            {
                throw new RoomDataValidationException(
                    $"Combat enemy slotIndex must be within [{MinSlotIndex}..{MaxSlotIndex}], got {slotIndex}.",
                    "slotIndex");
            }

            if (string.IsNullOrWhiteSpace(enemyUnitId))
            {
                throw new RoomDataValidationException(
                    "Combat enemy slot enemyUnitId cannot be null or whitespace.",
                    "enemyUnitId");
            }

            SlotIndex = slotIndex;
            EnemyUnitId = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(enemyUnitId.Trim(), "enemyUnitId");
        }
    }

    /// <summary>
    /// 战斗类房间（Battle / Elite / Boss）的不可变数据载荷。
    /// </summary>
    public sealed class CombatRoomPayload
    {
        public IReadOnlyList<CombatEnemySlot> EnemySlots { get; }
        public MapNodeType RewardTier { get; }
        public string BossPhaseProfileId { get; }
        public IReadOnlyList<CombatRoomRuleDefinition> Rules { get; }

        public CombatRoomPayload(
            IReadOnlyList<CombatEnemySlot> enemySlots,
            MapNodeType rewardTier,
            string bossPhaseProfileId = null,
            IReadOnlyList<CombatRoomRuleDefinition> rules = null)
        {
            if (enemySlots == null || enemySlots.Count == 0)
            {
                throw new RoomDataValidationException(
                    "Combat room requires at least one enemy slot in enemySlots.",
                    "combat.enemySlots");
            }

            if (!Enum.IsDefined(typeof(MapNodeType), rewardTier))
            {
                throw new RoomDataValidationException(
                    $"Invalid combat rewardTier '{rewardTier}'.",
                    "combat.rewardTier");
            }

            var seenSlots = new HashSet<int>();
            var copy = new CombatEnemySlot[enemySlots.Count];
            for (int i = 0; i < enemySlots.Count; i++)
            {
                CombatEnemySlot slot = enemySlots[i];
                if (slot == null)
                {
                    throw new RoomDataValidationException(
                        $"Combat enemy slot at index {i} cannot be null.",
                        $"combat.enemySlots[{i}]");
                }

                if (!seenSlots.Add(slot.SlotIndex))
                {
                    throw new RoomDataValidationException(
                        $"Duplicate combat enemy slotIndex {slot.SlotIndex}.",
                        $"combat.enemySlots[{i}].slotIndex");
                }

                copy[i] = slot;
            }

            CombatRoomRuleDefinition[] ruleCopy;
            if (rules == null || rules.Count == 0)
            {
                ruleCopy = Array.Empty<CombatRoomRuleDefinition>();
            }
            else
            {
                var seenRuleIds = new HashSet<string>(StringComparer.Ordinal);
                ruleCopy = new CombatRoomRuleDefinition[rules.Count];
                for (int i = 0; i < rules.Count; i++)
                {
                    CombatRoomRuleDefinition rule = rules[i];
                    if (rule == null)
                    {
                        throw new RoomDataValidationException(
                            $"Combat room rule at index {i} cannot be null.",
                            $"combat.rules[{i}]");
                    }

                    if (!seenRuleIds.Add(rule.RuleId))
                    {
                        throw new RoomDataValidationException(
                            $"Duplicate combat room ruleId '{rule.RuleId}'.",
                            $"combat.rules[{i}].ruleId");
                    }

                    ruleCopy[i] = rule;
                }
            }

            EnemySlots = Array.AsReadOnly(copy);
            RewardTier = rewardTier;
            BossPhaseProfileId = string.IsNullOrWhiteSpace(bossPhaseProfileId)
                ? null
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(bossPhaseProfileId.Trim(), "combat.bossPhaseProfileId");
            Rules = ruleCopy.Length == 0 ? Array.Empty<CombatRoomRuleDefinition>() : Array.AsReadOnly(ruleCopy);
        }
    }

    /// <summary>
    /// 事件选项的单条结算结果定义。
    /// </summary>
    public sealed class EventOutcomeDefinition
    {
        public EventOutcomeKind Kind { get; }
        public string TargetId { get; }
        public double Value { get; }

        public EventOutcomeDefinition(EventOutcomeKind kind, string targetId = null, double value = 0.0)
        {
            if (!Enum.IsDefined(typeof(EventOutcomeKind), kind))
            {
                throw new RoomDataValidationException($"Invalid EventOutcomeKind '{kind}'.", "kind");
            }

            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new RoomDataValidationException("Event outcome value must be a finite number.", "value");
            }

            string normalizedTarget = string.IsNullOrWhiteSpace(targetId)
                ? null
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(targetId.Trim(), "targetId");
            if (kind == EventOutcomeKind.RedirectToRoom && normalizedTarget == null)
            {
                throw new RoomDataValidationException(
                    "Event outcome with kind 'RedirectToRoom' requires a non-empty targetId.",
                    "targetId");
            }

            Kind = kind;
            TargetId = normalizedTarget;
            Value = value;
        }
    }

    /// <summary>
    /// 事件房间的单个玩家选项定义。
    /// </summary>
    public sealed class EventChoiceDefinition
    {
        public string ChoiceId { get; }
        public string Label { get; }
        public string RequirementTag { get; }
        public IReadOnlyList<string> ConditionTags { get; }
        public IReadOnlyList<string> ResultTexts { get; }
        public IReadOnlyList<EventOutcomeDefinition> Outcomes { get; }

        public EventChoiceDefinition(
            string choiceId,
            string label,
            IReadOnlyList<string> resultTexts,
            IReadOnlyList<EventOutcomeDefinition> outcomes = null,
            string requirementTag = null,
            IReadOnlyList<string> conditionTags = null)
        {
            if (string.IsNullOrWhiteSpace(choiceId))
            {
                throw new RoomDataValidationException("Event choiceId cannot be null or whitespace.", "choiceId");
            }

            if (string.IsNullOrWhiteSpace(label))
            {
                throw new RoomDataValidationException("Event choice label cannot be null or whitespace.", "label");
            }

            if (resultTexts == null || resultTexts.Count == 0)
            {
                throw new RoomDataValidationException(
                    $"Event choice '{choiceId.Trim()}' must define at least one resultText.",
                    "resultTexts");
            }

            var textCopy = new string[resultTexts.Count];
            for (int i = 0; i < resultTexts.Count; i++)
            {
                string text = resultTexts[i];
                if (string.IsNullOrWhiteSpace(text))
                {
                    throw new RoomDataValidationException(
                        $"Event choice '{choiceId.Trim()}' has empty resultTexts[{i}].",
                        $"resultTexts[{i}]");
                }

                textCopy[i] = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(text.Trim(), $"resultTexts[{i}]");
            }

            EventOutcomeDefinition[] outcomeCopy;
            if (outcomes == null || outcomes.Count == 0)
            {
                outcomeCopy = Array.Empty<EventOutcomeDefinition>();
            }
            else
            {
                outcomeCopy = new EventOutcomeDefinition[outcomes.Count];
                for (int i = 0; i < outcomes.Count; i++)
                {
                    EventOutcomeDefinition outcome = outcomes[i];
                    if (outcome == null)
                    {
                        throw new RoomDataValidationException(
                            $"Event choice '{choiceId.Trim()}' has null outcomes[{i}].",
                            $"outcomes[{i}]");
                    }

                    outcomeCopy[i] = outcome;
                }
            }

            ChoiceId = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(choiceId.Trim(), "choiceId");
            Label = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(label.Trim(), "label");
            RequirementTag = string.IsNullOrWhiteSpace(requirementTag)
                ? null
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(requirementTag.Trim(), "requirementTag");
            ConditionTags = RoomNarrativeValidationHelper.NormalizeConditionTags(conditionTags, "conditionTags");
            ResultTexts = Array.AsReadOnly(textCopy);
            Outcomes = outcomeCopy.Length == 0 ? Array.Empty<EventOutcomeDefinition>() : Array.AsReadOnly(outcomeCopy);
        }
    }

    /// <summary>
    /// 事件类房间（Event）的不可变数据载荷。
    /// 当 <see cref="DialogueTree"/> 有值时允许不填 bodyText/choices，由对话树驱动；二者并存时以对话树为主。
    /// </summary>
    public sealed class EventRoomPayload
    {
        public string BodyText { get; }
        public IReadOnlyList<EventChoiceDefinition> Choices { get; }
        public DialogueTreeDefinition DialogueTree { get; }
        public bool HasDialogueTree => DialogueTree != null;

        public EventRoomPayload(
            string bodyText,
            IReadOnlyList<EventChoiceDefinition> choices,
            DialogueTreeDefinition dialogueTree = null)
        {
            if (dialogueTree == null)
            {
                if (string.IsNullOrWhiteSpace(bodyText))
                {
                    throw new RoomDataValidationException("Event room bodyText cannot be null or whitespace.", "event.bodyText");
                }

                if (choices == null || choices.Count == 0)
                {
                    throw new RoomDataValidationException("Event room requires at least one choice.", "event.choices");
                }
            }

            EventChoiceDefinition[] copy;
            if (choices == null || choices.Count == 0)
            {
                copy = Array.Empty<EventChoiceDefinition>();
            }
            else
            {
                var seenChoiceIds = new HashSet<string>(StringComparer.Ordinal);
                copy = new EventChoiceDefinition[choices.Count];
                for (int i = 0; i < choices.Count; i++)
                {
                    EventChoiceDefinition choice = choices[i];
                    if (choice == null)
                    {
                        throw new RoomDataValidationException(
                            $"Event choice at index {i} cannot be null.",
                            $"event.choices[{i}]");
                    }

                    if (!seenChoiceIds.Add(choice.ChoiceId))
                    {
                        throw new RoomDataValidationException(
                            $"Duplicate event choiceId '{choice.ChoiceId}'.",
                            $"event.choices[{i}].choiceId");
                    }

                    copy[i] = choice;
                }
            }

            BodyText = string.IsNullOrWhiteSpace(bodyText)
                ? string.Empty
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(bodyText.Trim(), "event.bodyText");
            Choices = copy.Length == 0 ? Array.Empty<EventChoiceDefinition>() : Array.AsReadOnly(copy);
            DialogueTree = dialogueTree;
        }

        public bool TryGetChoice(string choiceId, out EventChoiceDefinition choice)
        {
            if (!string.IsNullOrWhiteSpace(choiceId))
            {
                string trimmed = choiceId.Trim();
                for (int i = 0; i < Choices.Count; i++)
                {
                    if (string.Equals(Choices[i].ChoiceId, trimmed, StringComparison.Ordinal))
                    {
                        choice = Choices[i];
                        return true;
                    }
                }
            }

            choice = null;
            return false;
        }

        /// <summary>在绑定的对话树中按 choiceId 检索分支选项。</summary>
        public bool TryGetDialogueChoice(string choiceId, out DialogueChoiceNode choice)
        {
            if (DialogueTree != null)
            {
                return DialogueTree.TryGetChoice(choiceId, out choice);
            }

            choice = null;
            return false;
        }
    }

    /// <summary>
    /// 奖励类房间（Reward）的不可变数据载荷。
    /// </summary>
    public sealed class RewardRoomPayload
    {
        public int BuffChoiceCount { get; }
        public double RelicChance { get; }
        public int CurrencyMin { get; }
        public int CurrencyMax { get; }
        public bool AllowSkip { get; }
        public DialogueTreeDefinition DialogueTree { get; }
        public bool HasDialogueTree => DialogueTree != null;

        public RewardRoomPayload(
            int buffChoiceCount,
            double relicChance,
            int currencyMin,
            int currencyMax,
            bool allowSkip,
            DialogueTreeDefinition dialogueTree = null)
        {
            if (buffChoiceCount < 0)
            {
                throw new RoomDataValidationException(
                    $"Reward buffChoiceCount must be >= 0, got {buffChoiceCount}.",
                    "reward.buffChoiceCount");
            }

            if (double.IsNaN(relicChance) || double.IsInfinity(relicChance) || relicChance < 0.0 || relicChance > 1.0)
            {
                throw new RoomDataValidationException(
                    $"Reward relicChance must be within [0.0, 1.0], got {relicChance}.",
                    "reward.relicChance");
            }

            if (currencyMin < 0)
            {
                throw new RoomDataValidationException(
                    $"Reward currencyMin must be >= 0, got {currencyMin}.",
                    "reward.currencyMin");
            }

            if (currencyMax < currencyMin)
            {
                throw new RoomDataValidationException(
                    $"Reward currencyMax ({currencyMax}) cannot be less than currencyMin ({currencyMin}).",
                    "reward.currencyMax");
            }

            BuffChoiceCount = buffChoiceCount;
            RelicChance = relicChance;
            CurrencyMin = currencyMin;
            CurrencyMax = currencyMax;
            AllowSkip = allowSkip;
            DialogueTree = dialogueTree;
        }
    }

    /// <summary>
    /// 商店单件货品/服务条目定义（不可变 DTO，零 UnityEngine 依赖）。
    /// </summary>
    public sealed class ShopItemOfferDefinition
    {
        public string OfferId { get; }
        public string DisplayName { get; }
        public string ItemKind { get; }
        public string TargetId { get; }
        public int Price { get; }
        public int Stock { get; }
        public string Description { get; }
        public IReadOnlyList<string> ConditionTags { get; }
        public string LoreText { get; }

        public ShopItemOfferDefinition(
            string offerId,
            string displayName,
            string itemKind,
            int price,
            int stock = 1,
            string targetId = null,
            string description = null,
            IReadOnlyList<string> conditionTags = null,
            string loreText = null)
        {
            if (string.IsNullOrWhiteSpace(offerId))
            {
                throw new RoomDataValidationException(
                    "Shop offerId cannot be null or whitespace.",
                    "shop.offers.offerId");
            }

            if (string.IsNullOrWhiteSpace(displayName))
            {
                throw new RoomDataValidationException(
                    $"Shop offer '{offerId.Trim()}' displayName cannot be null or whitespace.",
                    "shop.offers.displayName");
            }

            if (string.IsNullOrWhiteSpace(itemKind))
            {
                throw new RoomDataValidationException(
                    $"Shop offer '{offerId.Trim()}' itemKind cannot be null or whitespace.",
                    "shop.offers.itemKind");
            }

            if (price < 0)
            {
                throw new RoomDataValidationException(
                    $"Shop offer '{offerId.Trim()}' price must be >= 0, got {price}.",
                    "shop.offers.price");
            }

            if (stock < 0)
            {
                throw new RoomDataValidationException(
                    $"Shop offer '{offerId.Trim()}' stock must be >= 0, got {stock}.",
                    "shop.offers.stock");
            }

            OfferId = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(offerId.Trim(), "shop.offers.offerId");
            DisplayName = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(displayName.Trim(), "shop.offers.displayName");
            ItemKind = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(itemKind.Trim(), "shop.offers.itemKind");
            TargetId = string.IsNullOrWhiteSpace(targetId)
                ? null
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(targetId.Trim(), "shop.offers.targetId");
            Price = price;
            Stock = stock;
            Description = string.IsNullOrWhiteSpace(description)
                ? string.Empty
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(description.Trim(), "shop.offers.description");
            ConditionTags = RoomNarrativeValidationHelper.NormalizeConditionTags(conditionTags, "shop.offers.conditionTags");
            LoreText = string.IsNullOrWhiteSpace(loreText)
                ? string.Empty
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(loreText.Trim(), "shop.offers.loreText");
        }
    }

    /// <summary>
    /// 商店房间（Shop）的不可变数据载荷。
    /// </summary>
    public sealed class ShopRoomPayload
    {
        public IReadOnlyList<ShopItemOfferDefinition> Offers { get; }
        public int RelicSlotCount { get; }
        public int RefreshCost { get; }
        public bool AllowSkip { get; }
        public DialogueTreeDefinition DialogueTree { get; }

        public ShopRoomPayload(
            IReadOnlyList<ShopItemOfferDefinition> offers,
            int relicSlotCount = 0,
            int refreshCost = 0,
            bool allowSkip = true,
            DialogueTreeDefinition dialogueTree = null)
        {
            if (offers == null || offers.Count == 0)
            {
                throw new RoomDataValidationException(
                    "Shop room requires at least one item offer in offers.",
                    "shop.offers");
            }

            if (relicSlotCount < 0)
            {
                throw new RoomDataValidationException(
                    $"Shop relicSlotCount must be >= 0, got {relicSlotCount}.",
                    "shop.relicSlotCount");
            }

            if (refreshCost < 0)
            {
                throw new RoomDataValidationException(
                    $"Shop refreshCost must be >= 0, got {refreshCost}.",
                    "shop.refreshCost");
            }

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var copy = new ShopItemOfferDefinition[offers.Count];
            for (int i = 0; i < offers.Count; i++)
            {
                ShopItemOfferDefinition offer = offers[i];
                if (offer == null)
                {
                    throw new RoomDataValidationException(
                        $"Shop offer at index {i} cannot be null.",
                        $"shop.offers[{i}]");
                }

                if (!seenIds.Add(offer.OfferId))
                {
                    throw new RoomDataValidationException(
                        $"Duplicate shop offerId '{offer.OfferId}'.",
                        $"shop.offers[{i}].offerId");
                }

                copy[i] = offer;
            }

            Offers = Array.AsReadOnly(copy);
            RelicSlotCount = relicSlotCount;
            RefreshCost = refreshCost;
            AllowSkip = allowSkip;
            DialogueTree = dialogueTree;
        }
    }

    /// <summary>
    /// 休整/营地房间单个行动选项定义（不可变 DTO，零 UnityEngine 依赖）。
    /// </summary>
    public sealed class RestOptionDefinition
    {
        public string OptionId { get; }
        public string DisplayName { get; }
        public string Description { get; }
        public string ActionKind { get; }
        public double? Value { get; }
        public bool IsEnabled { get; }
        public IReadOnlyList<string> ConditionTags { get; }

        public RestOptionDefinition(
            string optionId,
            string displayName,
            string actionKind,
            string description = null,
            double? value = null,
            bool isEnabled = true,
            IReadOnlyList<string> conditionTags = null)
        {
            if (string.IsNullOrWhiteSpace(optionId))
            {
                throw new RoomDataValidationException(
                    "Rest optionId cannot be null or whitespace.",
                    "rest.options.optionId");
            }

            if (string.IsNullOrWhiteSpace(displayName))
            {
                throw new RoomDataValidationException(
                    $"Rest option '{optionId.Trim()}' displayName cannot be null or whitespace.",
                    "rest.options.displayName");
            }

            if (string.IsNullOrWhiteSpace(actionKind))
            {
                throw new RoomDataValidationException(
                    $"Rest option '{optionId.Trim()}' actionKind cannot be null or whitespace.",
                    "rest.options.actionKind");
            }

            if (value.HasValue && (double.IsNaN(value.Value) || double.IsInfinity(value.Value)))
            {
                throw new RoomDataValidationException(
                    $"Rest option '{optionId.Trim()}' value must be finite.",
                    "rest.options.value");
            }

            OptionId = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(optionId.Trim(), "rest.options.optionId");
            DisplayName = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(displayName.Trim(), "rest.options.displayName");
            Description = string.IsNullOrWhiteSpace(description)
                ? string.Empty
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(description.Trim(), "rest.options.description");
            ActionKind = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(actionKind.Trim(), "rest.options.actionKind");
            Value = value;
            IsEnabled = isEnabled;
            ConditionTags = RoomNarrativeValidationHelper.NormalizeConditionTags(conditionTags, "rest.options.conditionTags");
        }
    }

    /// <summary>
    /// 休整/营地房间（Rest）的不可变数据载荷。
    /// </summary>
    public sealed class RestRoomPayload
    {
        public IReadOnlyList<RestOptionDefinition> Options { get; }
        public bool AllowSkip { get; }
        public DialogueTreeDefinition DialogueTree { get; }

        public RestRoomPayload(
            IReadOnlyList<RestOptionDefinition> options,
            bool allowSkip = true,
            DialogueTreeDefinition dialogueTree = null)
        {
            if (options == null || options.Count == 0)
            {
                throw new RoomDataValidationException(
                    "Rest room requires at least one option in options.",
                    "rest.options");
            }

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var copy = new RestOptionDefinition[options.Count];
            for (int i = 0; i < options.Count; i++)
            {
                RestOptionDefinition option = options[i];
                if (option == null)
                {
                    throw new RoomDataValidationException(
                        $"Rest option at index {i} cannot be null.",
                        $"rest.options[{i}]");
                }

                if (!seenIds.Add(option.OptionId))
                {
                    throw new RoomDataValidationException(
                        $"Duplicate rest optionId '{option.OptionId}'.",
                        $"rest.options[{i}].optionId");
                }

                copy[i] = option;
            }

            Options = Array.AsReadOnly(copy);
            AllowSkip = allowSkip;
            DialogueTree = dialogueTree;
        }
    }

    /// <summary>
    /// 统一房间定义（不可变 DTO），涵盖 Battle / Elite / Boss / Event / Reward / Shop / Rest 七类房间及其通用元信息。
    /// </summary>
    public sealed class RoomDefinition
    {
        public const int CurrentSchemaVersion = 1;

        public int SchemaVersion { get; }
        public string RoomId { get; }
        public string DisplayName { get; }
        public MapNodeType NodeType { get; }
        public int LayerMin { get; }
        public int LayerMax { get; }
        public int Weight { get; }
        public string BgmKey { get; }
        public string IntroDialogue { get; }
        public IReadOnlyList<string> Tags { get; }
        public string LoreTag { get; }
        public string EventThreadId { get; }
        public IReadOnlyList<string> ConditionTags { get; }

        public CombatRoomPayload CombatPayload { get; }
        public EventRoomPayload EventPayload { get; }
        public RewardRoomPayload RewardPayload { get; }
        public ShopRoomPayload ShopPayload { get; }
        public RestRoomPayload RestPayload { get; }

        public bool IsCombatRoom =>
            NodeType == MapNodeType.Battle
            || NodeType == MapNodeType.Elite
            || NodeType == MapNodeType.Boss;

        public RoomDefinition(
            string roomId,
            string displayName,
            MapNodeType nodeType,
            int layerMin,
            int layerMax,
            int weight,
            string bgmKey = null,
            string introDialogue = null,
            IReadOnlyList<string> tags = null,
            CombatRoomPayload combatPayload = null,
            EventRoomPayload eventPayload = null,
            RewardRoomPayload rewardPayload = null,
            int schemaVersion = CurrentSchemaVersion,
            ShopRoomPayload shopPayload = null,
            RestRoomPayload restPayload = null,
            string loreTag = null,
            string eventThreadId = null,
            IReadOnlyList<string> conditionTags = null)
        {
            if (schemaVersion < 1)
            {
                throw new RoomDataValidationException(
                    $"Room schemaVersion must be >= 1, got {schemaVersion}.",
                    "schemaVersion");
            }

            if (string.IsNullOrWhiteSpace(roomId))
            {
                throw new RoomDataValidationException("Room roomId cannot be null or whitespace.", "roomId");
            }

            if (string.IsNullOrWhiteSpace(displayName))
            {
                throw new RoomDataValidationException("Room displayName cannot be null or whitespace.", "displayName");
            }

            if (!Enum.IsDefined(typeof(MapNodeType), nodeType))
            {
                throw new RoomDataValidationException($"Invalid MapNodeType '{nodeType}'.", "nodeType");
            }

            if (layerMin < 1)
            {
                throw new RoomDataValidationException($"Room layerMin must be >= 1, got {layerMin}.", "layerMin");
            }

            if (layerMax < layerMin)
            {
                throw new RoomDataValidationException(
                    $"Room layerMin ({layerMin}) cannot be greater than layerMax ({layerMax}).",
                    "layerMax");
            }

            if (weight < 0)
            {
                throw new RoomDataValidationException($"Room weight must be >= 0, got {weight}.", "weight");
            }

            if ((nodeType == MapNodeType.Battle || nodeType == MapNodeType.Elite || nodeType == MapNodeType.Boss)
                && combatPayload == null)
            {
                throw new RoomDataValidationException(
                    $"Combat room '{roomId.Trim()}' ({nodeType}) requires a non-null CombatRoomPayload.",
                    "combat");
            }

            if (nodeType == MapNodeType.Event && eventPayload == null)
            {
                throw new RoomDataValidationException(
                    $"Event room '{roomId.Trim()}' requires a non-null EventRoomPayload.",
                    "event");
            }

            if (nodeType == MapNodeType.Reward && rewardPayload == null)
            {
                throw new RoomDataValidationException(
                    $"Reward room '{roomId.Trim()}' requires a non-null RewardRoomPayload.",
                    "reward");
            }

            if (nodeType == MapNodeType.Shop && shopPayload == null)
            {
                throw new RoomDataValidationException(
                    $"Shop room '{roomId.Trim()}' requires a non-null ShopRoomPayload.",
                    "shop");
            }

            if (nodeType == MapNodeType.Rest && restPayload == null)
            {
                throw new RoomDataValidationException(
                    $"Rest room '{roomId.Trim()}' requires a non-null RestRoomPayload.",
                    "rest");
            }

            string[] tagCopy;
            if (tags == null || tags.Count == 0)
            {
                tagCopy = Array.Empty<string>();
            }
            else
            {
                var list = new List<string>(tags.Count);
                for (int i = 0; i < tags.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(tags[i]))
                    {
                        list.Add(RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(tags[i].Trim(), $"tags[{i}]"));
                    }
                }

                tagCopy = list.ToArray();
            }

            SchemaVersion = schemaVersion;
            RoomId = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(roomId.Trim(), "roomId");
            DisplayName = RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(displayName.Trim(), "displayName");
            NodeType = nodeType;
            LayerMin = layerMin;
            LayerMax = layerMax;
            Weight = weight;
            BgmKey = string.IsNullOrWhiteSpace(bgmKey)
                ? null
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(bgmKey.Trim(), "bgmKey");
            IntroDialogue = string.IsNullOrWhiteSpace(introDialogue)
                ? null
                : RoomNarrativeValidationHelper.ValidateNoForbiddenTriangle(introDialogue.Trim(), "introDialogue");
            Tags = tagCopy.Length == 0 ? Array.Empty<string>() : Array.AsReadOnly(tagCopy);
            LoreTag = RoomNarrativeValidationHelper.NormalizeOptionalTag(loreTag, "loreTag");
            EventThreadId = RoomNarrativeValidationHelper.NormalizeOptionalTag(eventThreadId, "eventThreadId");
            ConditionTags = RoomNarrativeValidationHelper.NormalizeConditionTags(conditionTags, "conditionTags");
            CombatPayload = combatPayload;
            EventPayload = eventPayload;
            RewardPayload = rewardPayload;
            ShopPayload = shopPayload;
            RestPayload = restPayload;
        }
    }

    /// <summary>
    /// 进入房间时的运行态上下文。
    /// </summary>
    public sealed class RoomContext
    {
        public RoomDefinition Room { get; }
        public int Layer { get; }
        public int Seed { get; }
        public string SourceNodeId { get; }
        public IReadOnlyList<string> PlayerTags { get; }

        public RoomContext(
            RoomDefinition room,
            int layer,
            int seed,
            string sourceNodeId = null,
            IReadOnlyList<string> playerTags = null)
        {
            if (room == null)
            {
                throw new ArgumentNullException(nameof(room));
            }

            if (layer < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(layer), layer, "Layer must be >= 1.");
            }

            Room = room;
            Layer = layer;
            Seed = seed;
            SourceNodeId = string.IsNullOrWhiteSpace(sourceNodeId) ? null : sourceNodeId.Trim();

            if (playerTags == null || playerTags.Count == 0)
            {
                PlayerTags = Array.Empty<string>();
            }
            else
            {
                var copy = new List<string>(playerTags.Count);
                for (int i = 0; i < playerTags.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(playerTags[i]))
                    {
                        copy.Add(playerTags[i].Trim());
                    }
                }

                PlayerTags = copy.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(copy.ToArray());
            }
        }
    }

    /// <summary>
    /// 战斗类房间启动后打包的只读敌军编组与奖励档位快照。
    /// </summary>
    public sealed class CombatFormationSnapshot
    {
        public IReadOnlyList<CombatEnemySlot> EnemySlots { get; }
        public MapNodeType RewardTier { get; }
        public string BossPhaseProfileId { get; }
        public bool IsBossEncounter { get; }

        public CombatFormationSnapshot(
            IReadOnlyList<CombatEnemySlot> enemySlots,
            MapNodeType rewardTier,
            string bossPhaseProfileId,
            bool isBossEncounter)
        {
            EnemySlots = enemySlots ?? throw new ArgumentNullException(nameof(enemySlots));
            RewardTier = rewardTier;
            BossPhaseProfileId = bossPhaseProfileId;
            IsBossEncounter = isBossEncounter;
        }
    }

    /// <summary>
    /// 单个房间的运行态会话对象，由 <see cref="IRoomHandler.Start"/> 创建并交给 <see cref="IRoomHandler.Complete"/> 结算。
    /// </summary>
    public sealed class RoomSession
    {
        private bool _isCompleted;

        public string SessionId { get; }
        public RoomDefinition Room { get; }
        public RoomContext Context { get; }
        public MapNodeType NodeType => Room.NodeType;
        public string IntroDialogue => Room.IntroDialogue;
        public CombatFormationSnapshot CombatSnapshot { get; }
        public EventRoomPayload EventData { get; }
        public RewardRoomPayload RewardData { get; }
        public ShopRoomPayload ShopData { get; }
        public RestRoomPayload RestData { get; }
        public int RolledCurrency { get; }
        public bool RolledRelicEligible { get; }
        public bool IsCompleted => _isCompleted;

        public RoomSession(
            string sessionId,
            RoomContext context,
            CombatFormationSnapshot combatSnapshot = null,
            EventRoomPayload eventData = null,
            RewardRoomPayload rewardData = null,
            int rolledCurrency = 0,
            bool rolledRelicEligible = false,
            ShopRoomPayload shopData = null,
            RestRoomPayload restData = null)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                throw new ArgumentException("SessionId cannot be null or whitespace.", nameof(sessionId));
            }

            Context = context ?? throw new ArgumentNullException(nameof(context));
            Room = context.Room;
            SessionId = sessionId.Trim();
            CombatSnapshot = combatSnapshot;
            EventData = eventData;
            RewardData = rewardData;
            ShopData = shopData;
            RestData = restData;
            RolledCurrency = rolledCurrency;
            RolledRelicEligible = rolledRelicEligible;
        }

        internal void MarkCompleted()
        {
            if (_isCompleted)
            {
                throw new InvalidOperationException($"RoomSession '{SessionId}' has already been completed.");
            }

            _isCompleted = true;
        }
    }

    /// <summary>
    /// 玩家在房间结算时提交的操作指令。
    /// </summary>
    public sealed class RoomPlayerAction
    {
        public RoomPlayerActionKind Kind { get; }
        public bool Victory { get; }
        public string ChoiceId { get; }
        public string SelectedRewardId { get; }
        public bool SkipReward { get; }

        public RoomPlayerAction(
            RoomPlayerActionKind kind,
            bool victory = true,
            string choiceId = null,
            string selectedRewardId = null,
            bool skipReward = false)
        {
            Kind = kind;
            Victory = victory;
            ChoiceId = string.IsNullOrWhiteSpace(choiceId) ? null : choiceId.Trim();
            SelectedRewardId = string.IsNullOrWhiteSpace(selectedRewardId) ? null : selectedRewardId.Trim();
            SkipReward = skipReward;
        }

        public static RoomPlayerAction ForCombat(bool victory = true)
        {
            return new RoomPlayerAction(RoomPlayerActionKind.CompleteCombat, victory: victory);
        }

        public static RoomPlayerAction ForEventChoice(string choiceId)
        {
            if (string.IsNullOrWhiteSpace(choiceId))
            {
                throw new ArgumentException("Event choiceId cannot be null or whitespace.", nameof(choiceId));
            }

            return new RoomPlayerAction(RoomPlayerActionKind.SelectEventChoice, choiceId: choiceId);
        }

        public static RoomPlayerAction ForRewardClaim(string selectedRewardId = null)
        {
            return new RoomPlayerAction(RoomPlayerActionKind.ClaimReward, selectedRewardId: selectedRewardId, skipReward: false);
        }

        public static RoomPlayerAction ForRewardSkip()
        {
            return new RoomPlayerAction(RoomPlayerActionKind.SkipReward, skipReward: true);
        }
    }

    /// <summary>
    /// 房间结算后的标准化不可变产出，供上层流程控制器决定推进、奖励发放或重定向到目标房间。
    /// </summary>
    public sealed class RoomOutcome
    {
        public RoomOutcomeStatus Status { get; }
        public string RoomId { get; }
        public MapNodeType NodeType { get; }
        public bool IsSuccess => Status != RoomOutcomeStatus.Failed;
        public bool HasRedirect => !string.IsNullOrEmpty(RedirectTargetRoomId);
        public string RedirectTargetRoomId { get; }
        public MapNodeType? GrantedRewardTier { get; }
        public string BossPhaseProfileId { get; }
        public string SelectedChoiceId { get; }
        public IReadOnlyList<string> ResultTexts { get; }
        public IReadOnlyList<EventOutcomeDefinition> EventOutcomes { get; }
        public int BuffChoiceCount { get; }
        public double RelicChance { get; }
        public int GrantedCurrency { get; }
        public bool RelicGranted { get; }
        public bool AllowSkip { get; }
        public string SelectedRewardId { get; }
        public string Summary { get; }

        public RoomOutcome(
            RoomOutcomeStatus status,
            string roomId,
            MapNodeType nodeType,
            string redirectTargetRoomId = null,
            MapNodeType? grantedRewardTier = null,
            string bossPhaseProfileId = null,
            string selectedChoiceId = null,
            IReadOnlyList<string> resultTexts = null,
            IReadOnlyList<EventOutcomeDefinition> eventOutcomes = null,
            int buffChoiceCount = 0,
            double relicChance = 0.0,
            int grantedCurrency = 0,
            bool relicGranted = false,
            bool allowSkip = false,
            string selectedRewardId = null,
            string summary = null)
        {
            Status = status;
            RoomId = string.IsNullOrWhiteSpace(roomId) ? string.Empty : roomId.Trim();
            NodeType = nodeType;
            RedirectTargetRoomId = string.IsNullOrWhiteSpace(redirectTargetRoomId) ? null : redirectTargetRoomId.Trim();
            GrantedRewardTier = grantedRewardTier;
            BossPhaseProfileId = string.IsNullOrWhiteSpace(bossPhaseProfileId) ? null : bossPhaseProfileId.Trim();
            SelectedChoiceId = string.IsNullOrWhiteSpace(selectedChoiceId) ? null : selectedChoiceId.Trim();
            ResultTexts = resultTexts ?? Array.Empty<string>();
            EventOutcomes = eventOutcomes ?? Array.Empty<EventOutcomeDefinition>();
            BuffChoiceCount = buffChoiceCount;
            RelicChance = relicChance;
            GrantedCurrency = grantedCurrency;
            RelicGranted = relicGranted;
            AllowSkip = allowSkip;
            SelectedRewardId = string.IsNullOrWhiteSpace(selectedRewardId) ? null : selectedRewardId.Trim();
            Summary = summary ?? string.Empty;
        }
    }

    internal static class RoomNarrativeValidationHelper
    {
        public const char ForbiddenTriangleSymbol = '\u25B6';

        public static string ValidateNoForbiddenTriangle(string value, string fieldPath)
        {
            if (!string.IsNullOrEmpty(value) && value.IndexOf(ForbiddenTriangleSymbol) >= 0)
            {
                throw new RoomDataValidationException(
                    $"Property '{fieldPath}' cannot contain forbidden symbol U+25B6.",
                    fieldPath);
            }

            return value;
        }

        public static string NormalizeOptionalTag(string raw, string fieldPath)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            ValidateNoForbiddenTriangle(raw, fieldPath);
            return raw.Trim();
        }

        public static IReadOnlyList<string> NormalizeConditionTags(IReadOnlyList<string> source, string fieldPath)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<string>();
            }

            var list = new List<string>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                string item = source[i];
                if (string.IsNullOrWhiteSpace(item))
                {
                    continue;
                }

                if (item.IndexOf(ForbiddenTriangleSymbol) >= 0)
                {
                    throw new RoomDataValidationException(
                        $"Property '{fieldPath}[{i}]' cannot contain forbidden symbol U+25B6.",
                        $"{fieldPath}[{i}]");
                }

                list.Add(item.Trim());
            }

            return list.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(list.ToArray());
        }
    }
}
