using System;
using System.Collections.Generic;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;
using StarGrid.Core.Draft;
using StarGrid.Core.Relic;

namespace StarGrid.Core.Rooms
{
    /// <summary>
    /// 商店货架分区枚举（遗物 / 词条与祝福 / 回血维修 / 其他）。
    /// </summary>
    public enum ShopSectionKind
    {
        Relic = 0,
        Buff = 1,
        Heal = 2,
        Other = 3
    }

    /// <summary>
    /// 商店商品不可购原因分类。
    /// </summary>
    public enum ShopPurchaseFailureKind
    {
        None = 0,
        OfferNotFound = 1,
        InsufficientCurrency = 2,
        OutOfStock = 3,
        StackCapReached = 4,
        AlreadyOwned = 5,
        ConditionNotMet = 6
    }

    /// <summary>
    /// 单个商店货品的运行态视图快照（含分区、有效定价、剩余库存、碎片化叙事、可购判定与中文不可购提示）。
    /// </summary>
    public sealed class ShopOfferRuntimeState
    {
        public ShopItemOfferDefinition Definition { get; }
        public ShopSectionKind Section { get; }
        public int EffectivePrice { get; }
        public int RemainingStock { get; }
        public bool CanPurchase { get; }
        public ShopPurchaseFailureKind FailureKind { get; }
        public string UnpurchasableReason { get; }
        public string LoreText { get; }

        public ShopOfferRuntimeState(
            ShopItemOfferDefinition definition,
            ShopSectionKind section,
            int remainingStock,
            bool canPurchase,
            ShopPurchaseFailureKind failureKind,
            string unpurchasableReason,
            int? effectivePrice = null,
            string loreText = null)
        {
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
            Section = section;
            EffectivePrice = effectivePrice ?? definition.Price;
            RemainingStock = Math.Max(0, remainingStock);
            CanPurchase = canPurchase;
            FailureKind = failureKind;
            UnpurchasableReason = unpurchasableReason ?? string.Empty;
            LoreText = string.IsNullOrWhiteSpace(loreText) ? definition.LoreText : loreText.Trim();
        }
    }

    /// <summary>
    /// 商店购买结算结果快照。
    /// </summary>
    public sealed class ShopPurchaseResult
    {
        public bool Success { get; }
        public ShopPurchaseFailureKind FailureKind { get; }
        public string Message { get; }
        public int CurrencySpent { get; }
        public int RemainingCurrency { get; }
        public int TotalHealed { get; }
        public string GrantedTargetId { get; }

        public ShopPurchaseResult(
            bool success,
            ShopPurchaseFailureKind failureKind,
            string message,
            int currencySpent,
            int remainingCurrency,
            int totalHealed = 0,
            string grantedTargetId = null)
        {
            Success = success;
            FailureKind = failureKind;
            Message = message ?? string.Empty;
            CurrencySpent = currencySpent;
            RemainingCurrency = remainingCurrency;
            TotalHealed = totalHealed;
            GrantedTargetId = grantedTargetId;
        }
    }

    /// <summary>
    /// T49/T50 商店房间纯 C# 核心控制器（零 UnityEngine 依赖）：
    /// - 支持刷新递增成本（BaseRefreshCost + RefreshCount * RefreshCostIncrement）；
    /// - 支持分区展示（遗物 / 词条与祝福 / 回血维修）；
    /// - 支持按遗物星级基础定价（1★=75 / 2★=115 / 3★=190）与常规刷新池按层数分档（1~4 层 70/30，5 层起 40/60）并彻底隔离 3 星；
    /// - 提供清晰的不可购原因判定（“金币不足”、“已售罄”、“已达上限”、条件未满足）；
    /// - 结算复用 <see cref="CombatEffectExecutor"/>、<see cref="BuffSystem"/> 与 <see cref="RelicInventory"/>。
    /// </summary>
    public sealed class ShopRoomController
    {
        public const int DefaultRefreshCostIncrement = 15;
        public const double DefaultHealPackRatio = 0.30;

        /// <summary>1 星遗物商店基础参考价（星尘）。</summary>
        public const int BasePriceOneStarRelic = 75;

        /// <summary>2 星遗物商店基础参考价（星尘）。</summary>
        public const int BasePriceTwoStarRelic = 115;

        /// <summary>3 星遗物参考价（仅作特殊事件/暗舱参考，严禁进入常规刷新池）。</summary>
        public const int BasePriceThreeStarRelic = 190;

        /// <summary>常规刷新池前段分层上限（1~4 层采用 70/30，第 5 层起采用 40/60）。</summary>
        public const int EarlyLayerMaxInclusive = 4;

        public const int EarlyLayerOneStarWeight = 70;
        public const int EarlyLayerTwoStarWeight = 30;
        public const int LateLayerOneStarWeight = 40;
        public const int LateLayerTwoStarWeight = 60;

        private readonly RoomDefinition _room;
        private readonly ShopRoomPayload _payload;
        private readonly int _refreshCostIncrement;
        private readonly ShopBuffFusionService _fusionService;
        private readonly List<ShopItemOfferDefinition> _activeOffers = new List<ShopItemOfferDefinition>();
        private readonly Dictionary<string, int> _remainingStock = new Dictionary<string, int>(StringComparer.Ordinal);
        private int _refreshCount;

        public RoomDefinition Room => _room;
        public ShopRoomPayload Payload => _payload;
        public IReadOnlyList<ShopItemOfferDefinition> ActiveOffers => Array.AsReadOnly(_activeOffers.ToArray());
        public int BaseRefreshCost => _payload.RefreshCost;
        public int RefreshCostIncrement => _refreshCostIncrement;
        public int RefreshCount => _refreshCount;
        public int CurrentRefreshCost => BaseRefreshCost + (_refreshCount * _refreshCostIncrement);
        public ShopBuffFusionService FusionService => _fusionService;
        public int CurrentFusionCost => _fusionService.CurrentFusionCost;
        public int CompletedFusionsCount => _fusionService.CompletedFusionsCount;

        public ShopRoomController(
            RoomDefinition room,
            int refreshCostIncrement = DefaultRefreshCostIncrement,
            ShopBuffFusionService fusionService = null)
        {
            if (room == null)
            {
                throw new ArgumentNullException(nameof(room));
            }

            if (room.ShopPayload == null)
            {
                throw new ArgumentException($"Room '{room.RoomId}' does not contain a ShopRoomPayload.", nameof(room));
            }

            if (refreshCostIncrement < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(refreshCostIncrement), "RefreshCostIncrement cannot be negative.");
            }

            _room = room;
            _payload = room.ShopPayload;
            _refreshCostIncrement = refreshCostIncrement;
            _fusionService = fusionService ?? new ShopBuffFusionService();
            _activeOffers.AddRange(_payload.Offers);
            ResetStocks();
        }

        /// <summary>按遗物星级返回商店基础参考价（1★=75 / 2★=115 / 3★=190）。</summary>
        public static int GetBaseRelicPrice(RarityTier rarity)
        {
            RarityTierUtility.Validate(rarity, nameof(rarity));
            switch (rarity)
            {
                case RarityTier.OneStar:
                    return BasePriceOneStarRelic;
                case RarityTier.TwoStar:
                    return BasePriceTwoStarRelic;
                case RarityTier.ThreeStar:
                    return BasePriceThreeStarRelic;
                default:
                    throw new ArgumentOutOfRangeException(nameof(rarity), rarity, "Unsupported RarityTier.");
            }
        }

        /// <summary>按遗物整型星级（1/2/3）返回商店基础参考价。</summary>
        public static int GetBaseRelicPrice(int star)
        {
            var tier = (RarityTier)star;
            RarityTierUtility.Validate(tier, nameof(star));
            return GetBaseRelicPrice(tier);
        }

        /// <summary>按遗物定义返回商店基础参考价。</summary>
        public static int GetBaseRelicPrice(RelicDefinition relic)
        {
            if (relic == null)
            {
                throw new ArgumentNullException(nameof(relic));
            }

            return GetBaseRelicPrice(relic.Rarity);
        }

        /// <summary>
        /// 解析单件商店货品的有效售价：
        /// 若 JSON 显式配置了正数 price 则以 JSON 覆写为准；
        /// 若遗物类货品 price == 0，则自动按遗物星级回落至基础参考价（1★=75 / 2★=115 / 3★=190）。
        /// </summary>
        public static int ResolveEffectiveOfferPrice(ShopItemOfferDefinition offer, RelicCatalog relicCatalog = null)
        {
            if (offer == null)
            {
                throw new ArgumentNullException(nameof(offer));
            }

            if (offer.Price > 0)
            {
                return offer.Price;
            }

            if (ClassifySection(offer.ItemKind) == ShopSectionKind.Relic && !string.IsNullOrWhiteSpace(offer.TargetId))
            {
                RelicCatalog catalog = relicCatalog ?? RelicCatalog.Default;
                if (catalog.TryGetById(offer.TargetId, out RelicDefinition relic))
                {
                    return GetBaseRelicPrice(relic.Rarity);
                }
            }

            return offer.Price;
        }

        /// <summary>
        /// 返回商店常规刷新池在指定层数下的 1★ / 2★ 抽取权重（1~4 层：70/30；5 层起：40/60；3★ 恒为 0）。
        /// </summary>
        public static void GetRegularRelicPoolWeights(
            int currentLayer,
            out int oneStarWeight,
            out int twoStarWeight)
        {
            if (currentLayer <= EarlyLayerMaxInclusive)
            {
                oneStarWeight = EarlyLayerOneStarWeight;
                twoStarWeight = EarlyLayerTwoStarWeight;
            }
            else
            {
                oneStarWeight = LateLayerOneStarWeight;
                twoStarWeight = LateLayerTwoStarWeight;
            }
        }

        /// <summary>
        /// 从常规商店刷新池按层数分档抽取未持有遗物货品：
        /// - 严格隔离 3 星遗物（仅从 1~2 星未持有池中抽取，1~2 星抽空时返回空而不泄漏 3 星）；
        /// - 1~4 层采用 1★ 70% / 2★ 30%，第 5 层起采用 1★ 40% / 2★ 60%；
        /// - 自动按星级填入基础售价（1★=75 / 2★=115）并透传 <see cref="RelicDefinition.LoreText"/>。
        /// </summary>
        public static IReadOnlyList<ShopItemOfferDefinition> RollDynamicRelicOffers(
            RelicCatalog catalog,
            IEnumerable<string> ownedRelicIds,
            int slotCount,
            int currentLayer,
            IRandomSource random)
        {
            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            if (slotCount <= 0)
            {
                return Array.Empty<ShopItemOfferDefinition>();
            }

            RelicCatalog effectiveCatalog = catalog ?? RelicCatalog.Default;
            IReadOnlyList<RelicDefinition> unowned = effectiveCatalog.GetUnowned(ownedRelicIds);
            if (unowned.Count == 0)
            {
                return Array.Empty<ShopItemOfferDefinition>();
            }

            var oneStarPool = new List<RelicDefinition>();
            var twoStarPool = new List<RelicDefinition>();
            for (int i = 0; i < unowned.Count; i++)
            {
                RelicDefinition relic = unowned[i];
                if (relic.BossOnly || relic.EventOnly || relic.EasterEggOnly)
                {
                    continue;
                }

                if (relic.Rarity == RarityTier.OneStar)
                {
                    oneStarPool.Add(relic);
                }
                else if (relic.Rarity == RarityTier.TwoStar)
                {
                    twoStarPool.Add(relic);
                }
                // RarityTier.ThreeStar、BossOnly 主线遗物与 EventOnly 事件遗物严格隔离，绝不进入常规商店刷新池
            }

            int totalEligible = oneStarPool.Count + twoStarPool.Count;
            if (totalEligible == 0)
            {
                return Array.Empty<ShopItemOfferDefinition>();
            }

            GetRegularRelicPoolWeights(currentLayer, out int w1, out int w2);
            int targetCount = Math.Min(slotCount, totalEligible);
            var offers = new ShopItemOfferDefinition[targetCount];

            for (int i = 0; i < targetCount; i++)
            {
                List<RelicDefinition> chosenTierPool;
                if (oneStarPool.Count > 0 && twoStarPool.Count > 0)
                {
                    int roll = random.NextInclusive(1, w1 + w2);
                    chosenTierPool = roll <= w1 ? oneStarPool : twoStarPool;
                }
                else
                {
                    chosenTierPool = oneStarPool.Count > 0 ? oneStarPool : twoStarPool;
                }

                int pickIndex = random.NextInclusive(0, chosenTierPool.Count - 1);
                RelicDefinition chosen = chosenTierPool[pickIndex];
                chosenTierPool.RemoveAt(pickIndex);

                offers[i] = new ShopItemOfferDefinition(
                    offerId: $"OFFER_DYNAMIC_RELIC_{chosen.RelicId}",
                    displayName: chosen.DisplayName,
                    itemKind: "Relic",
                    price: GetBaseRelicPrice(chosen.Rarity),
                    stock: 1,
                    targetId: chosen.RelicId,
                    description: chosen.Description,
                    conditionTags: Array.Empty<string>(),
                    loreText: chosen.LoreText);
            }

            return Array.AsReadOnly(offers);
        }

        public static ShopSectionKind ClassifySection(string itemKind)
        {
            if (string.IsNullOrWhiteSpace(itemKind))
            {
                return ShopSectionKind.Other;
            }

            string normalized = itemKind.Trim();
            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "Relic"))
            {
                return ShopSectionKind.Relic;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "Buff")
                || StringComparer.OrdinalIgnoreCase.Equals(normalized, "Keyword"))
            {
                return ShopSectionKind.Buff;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "Heal")
                || StringComparer.OrdinalIgnoreCase.Equals(normalized, "Consumable")
                || StringComparer.OrdinalIgnoreCase.Equals(normalized, "Service"))
            {
                return ShopSectionKind.Heal;
            }

            return ShopSectionKind.Other;
        }

        public static string GetSectionDisplayName(ShopSectionKind section)
        {
            switch (section)
            {
                case ShopSectionKind.Relic:
                    return "遗物区";
                case ShopSectionKind.Buff:
                    return "词条与模组区";
                case ShopSectionKind.Heal:
                    return "回血与维修区";
                default:
                    return "其他补给";
            }
        }

        public int GetRemainingStock(string offerId)
        {
            if (string.IsNullOrWhiteSpace(offerId))
            {
                return 0;
            }

            return _remainingStock.TryGetValue(offerId.Trim(), out int stock) ? stock : 0;
        }

        public ShopOfferRuntimeState EvaluateOffer(
            string offerId,
            int currency,
            NarrativeEvaluationContext narrativeContext = null,
            BuffSystem buffSystem = null,
            RelicInventory relicInventory = null,
            RelicCatalog relicCatalog = null)
        {
            ShopItemOfferDefinition offer = FindOffer(offerId);
            if (offer == null)
            {
                return null;
            }

            return EvaluateOfferInternal(offer, currency, narrativeContext, buffSystem, relicInventory, relicCatalog);
        }

        /// <summary>获取全部货品运行态列表（保持当前货架顺序）。</summary>
        public IReadOnlyList<ShopOfferRuntimeState> GetAllOfferStates(
            int currency,
            NarrativeEvaluationContext narrativeContext = null,
            BuffSystem buffSystem = null,
            RelicInventory relicInventory = null,
            RelicCatalog relicCatalog = null)
        {
            var result = new ShopOfferRuntimeState[_activeOffers.Count];
            for (int i = 0; i < _activeOffers.Count; i++)
            {
                result[i] = EvaluateOfferInternal(_activeOffers[i], currency, narrativeContext, buffSystem, relicInventory, relicCatalog);
            }

            return Array.AsReadOnly(result);
        }

        /// <summary>按指定分区（遗物 / 词条与模组 / 回血与维修）过滤获取货品列表。</summary>
        public IReadOnlyList<ShopOfferRuntimeState> GetOffersBySection(
            ShopSectionKind section,
            int currency,
            NarrativeEvaluationContext narrativeContext = null,
            BuffSystem buffSystem = null,
            RelicInventory relicInventory = null,
            RelicCatalog relicCatalog = null)
        {
            var list = new List<ShopOfferRuntimeState>();
            for (int i = 0; i < _activeOffers.Count; i++)
            {
                if (ClassifySection(_activeOffers[i].ItemKind) == section)
                {
                    list.Add(EvaluateOfferInternal(_activeOffers[i], currency, narrativeContext, buffSystem, relicInventory, relicCatalog));
                }
            }

            return list.Count == 0 ? Array.Empty<ShopOfferRuntimeState>() : Array.AsReadOnly(list.ToArray());
        }

        /// <summary>检查当前是否可支付递增后的刷新费用。</summary>
        public bool CanRefresh(int currency, out string reason)
        {
            int cost = CurrentRefreshCost;
            if (currency < cost)
            {
                reason = $"金币不足（刷新需要 {cost}，当前 {currency}）";
                return false;
            }

            reason = string.Empty;
            return true;
        }

        /// <summary>执行商店刷新：扣除当前递增刷新费用、递增刷新次数并补满当前静态货架库存。</summary>
        public bool TryRefresh(ref int currency, out int costPaid, out string message)
        {
            int cost = CurrentRefreshCost;
            if (currency < cost)
            {
                costPaid = 0;
                message = $"金币不足（刷新需要 {cost}，当前 {currency}）";
                return false;
            }

            currency -= cost;
            costPaid = cost;
            _refreshCount++;
            ResetStocks();
            message = $"已刷新货架（消耗 {cost} 星尘），下次刷新成本 {CurrentRefreshCost} 星尘。";
            return true;
        }

        /// <summary>
        /// 执行带分层遗物池的商店刷新：扣除递增刷新费用，保留非遗物货品与条件特供货品，
        /// 并按当前层数重新从 1~2 星未持有池抽取常规遗物槽位（严格隔离 3 星）。
        /// </summary>
        public bool TryRefreshWithDynamicRelics(
            ref int currency,
            RelicCatalog relicCatalog,
            IEnumerable<string> ownedRelicIds,
            int currentLayer,
            IRandomSource random,
            out int costPaid,
            out string message)
        {
            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            int cost = CurrentRefreshCost;
            if (currency < cost)
            {
                costPaid = 0;
                message = $"金币不足（刷新需要 {cost}，当前 {currency}）";
                return false;
            }

            currency -= cost;
            costPaid = cost;
            _refreshCount++;

            var excludedRelicIds = new HashSet<string>(StringComparer.Ordinal);
            if (ownedRelicIds != null)
            {
                foreach (string id in ownedRelicIds)
                {
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        excludedRelicIds.Add(id.Trim());
                    }
                }
            }

            var rebuilt = new List<ShopItemOfferDefinition>();
            IReadOnlyList<ShopItemOfferDefinition> staticOffers = _payload.Offers;
            for (int i = 0; i < staticOffers.Count; i++)
            {
                ShopItemOfferDefinition offer = staticOffers[i];
                bool isRegularRelicOffer = ClassifySection(offer.ItemKind) == ShopSectionKind.Relic
                    && offer.ConditionTags.Count == 0;
                if (isRegularRelicOffer)
                {
                    continue;
                }

                rebuilt.Add(offer);
                if (ClassifySection(offer.ItemKind) == ShopSectionKind.Relic && !string.IsNullOrWhiteSpace(offer.TargetId))
                {
                    excludedRelicIds.Add(offer.TargetId);
                }
            }

            int dynamicSlots = _payload.RelicSlotCount > 0 ? _payload.RelicSlotCount : 2;
            IReadOnlyList<ShopItemOfferDefinition> rolledRelics = RollDynamicRelicOffers(
                relicCatalog ?? RelicCatalog.Default,
                excludedRelicIds,
                dynamicSlots,
                currentLayer,
                random);

            rebuilt.InsertRange(0, rolledRelics);
            _activeOffers.Clear();
            _activeOffers.AddRange(rebuilt);
            ResetStocks();

            message = $"已刷新货架（消耗 {cost} 星尘），下次刷新成本 {CurrentRefreshCost} 星尘。";
            return true;
        }

        /// <summary>执行指定货品购买并结算效果（支持指定 targetId 与 targetId 为空的随机 Buff/遗物商品）。</summary>
        public ShopPurchaseResult TryPurchase(
            string offerId,
            ref int currency,
            IReadOnlyList<ICharacterBase> partyUnits = null,
            NarrativeEvaluationContext narrativeContext = null,
            BuffSystem buffSystem = null,
            RelicInventory relicInventory = null,
            RelicCatalog relicCatalog = null,
            IRandomSource random = null)
        {
            ShopItemOfferDefinition offer = FindOffer(offerId);
            if (offer == null)
            {
                return new ShopPurchaseResult(
                    success: false,
                    failureKind: ShopPurchaseFailureKind.OfferNotFound,
                    message: $"未找到商品：{offerId}",
                    currencySpent: 0,
                    remainingCurrency: currency);
            }

            ShopOfferRuntimeState state = EvaluateOfferInternal(
                offer,
                currency,
                narrativeContext,
                buffSystem,
                relicInventory,
                relicCatalog);
            if (!state.CanPurchase)
            {
                return new ShopPurchaseResult(
                    success: false,
                    failureKind: state.FailureKind,
                    message: state.UnpurchasableReason,
                    currencySpent: 0,
                    remainingCurrency: currency);
            }

            int effectivePrice = state.EffectivePrice;
            currency -= effectivePrice;
            _remainingStock[offer.OfferId] = Math.Max(0, _remainingStock[offer.OfferId] - 1);

            int totalHealed = 0;
            string grantedTargetId = offer.TargetId;
            string effectSuffix = string.Empty;
            ShopSectionKind section = ClassifySection(offer.ItemKind);

            if (section == ShopSectionKind.Heal)
            {
                if (partyUnits != null)
                {
                    for (int i = 0; i < partyUnits.Count; i++)
                    {
                        ICharacterBase unit = partyUnits[i];
                        if (unit != null && unit.IsAlive)
                        {
                            totalHealed += CombatEffectExecutor.HealUnitByMaxHpPercent(unit, DefaultHealPackRatio);
                        }
                    }
                }

                effectSuffix = totalHealed > 0
                    ? $"，全队恢复 {totalHealed} 点生命"
                    : "，全队状态已整备完毕";
            }
            else if (section == ShopSectionKind.Buff && buffSystem != null)
            {
                BuffDefinition grantedBuff = null;
                if (!string.IsNullOrWhiteSpace(offer.TargetId))
                {
                    buffSystem.TryGrantBuffDirect(offer.TargetId, out grantedBuff);
                }
                else
                {
                    BuffDefinition picked = PickEligibleRandomBuff(buffSystem, random);
                    if (picked != null)
                    {
                        buffSystem.TryGrantBuffDirect(picked.BuffId, out grantedBuff);
                    }
                }

                if (grantedBuff != null)
                {
                    grantedTargetId = grantedBuff.BuffId;
                    effectSuffix = $"，获得模组【{grantedBuff.DisplayName}】";
                }
            }
            else if (section == ShopSectionKind.Relic && relicInventory != null)
            {
                RelicCatalog catalog = relicCatalog ?? RelicCatalog.Default;
                RelicDefinition grantedRelic = null;
                if (!string.IsNullOrWhiteSpace(offer.TargetId))
                {
                    if (catalog.TryGetById(offer.TargetId, out RelicDefinition specificRelic)
                        && relicInventory.TryAdd(specificRelic))
                    {
                        grantedRelic = specificRelic;
                    }
                }
                else
                {
                    RelicDefinition rolled = PickEligibleRandomRegularRelic(catalog, relicInventory, random, currency);
                    if (rolled != null && relicInventory.TryAdd(rolled))
                    {
                        grantedRelic = rolled;
                    }
                }

                if (grantedRelic != null)
                {
                    grantedTargetId = grantedRelic.RelicId;
                    effectSuffix = $"，获得遗物【{grantedRelic.DisplayName}】";
                }
            }

            return new ShopPurchaseResult(
                success: true,
                failureKind: ShopPurchaseFailureKind.None,
                message: $"已购买【{offer.DisplayName}】（消耗 {effectivePrice} 星尘，剩余 {currency} 星尘）{effectSuffix}。",
                currencySpent: effectivePrice,
                remainingCurrency: currency,
                totalHealed: totalHealed,
                grantedTargetId: grantedTargetId);
        }

        /// <summary>直接购买中排遗物货架中的单件常规遗物（1★=75 / 2★=115；严禁常规商店购买 3★ 遗物）。</summary>
        public ShopPurchaseResult TryPurchaseDirectRelic(
            RelicDefinition relic,
            ref int currency,
            RelicInventory relicInventory)
        {
            if (relic == null)
            {
                return new ShopPurchaseResult(
                    success: false,
                    failureKind: ShopPurchaseFailureKind.OfferNotFound,
                    message: "未找到对应遗物。",
                    currencySpent: 0,
                    remainingCurrency: currency);
            }

            if (relic.Rarity == RarityTier.ThreeStar)
            {
                return new ShopPurchaseResult(
                    success: false,
                    failureKind: ShopPurchaseFailureKind.ConditionNotMet,
                    message: "3★ 特殊机制遗物仅限 Boss 战奖励获取，常规商店不直接出售。",
                    currencySpent: 0,
                    remainingCurrency: currency);
            }

            if (relicInventory != null && relicInventory.Contains(relic.RelicId))
            {
                return new ShopPurchaseResult(
                    success: false,
                    failureKind: ShopPurchaseFailureKind.AlreadyOwned,
                    message: $"已达上限（已持有遗物【{relic.DisplayName}】）",
                    currencySpent: 0,
                    remainingCurrency: currency);
            }

            int price = GetBaseRelicPrice(relic.Rarity);
            if (currency < price)
            {
                return new ShopPurchaseResult(
                    success: false,
                    failureKind: ShopPurchaseFailureKind.InsufficientCurrency,
                    message: $"金币不足（需要 {price}，当前 {currency}）",
                    currencySpent: 0,
                    remainingCurrency: currency);
            }

            currency -= price;
            relicInventory?.TryAdd(relic);

            return new ShopPurchaseResult(
                success: true,
                failureKind: ShopPurchaseFailureKind.None,
                message: $"已购买遗物【{relic.DisplayName}】（消耗 {price} 星尘，剩余 {currency} 星尘）。",
                currencySpent: price,
                remainingCurrency: currency,
                totalHealed: 0,
                grantedTargetId: relic.RelicId);
        }

        /// <summary>T78 返回当前商店中基于已持有 Buff 可融合的全部 FusionEx 配方列表。</summary>
        public IReadOnlyList<BuffDefinition> GetAvailableFusionRecipes(BuffSystem buffSystem)
        {
            if (buffSystem == null)
            {
                return Array.Empty<BuffDefinition>();
            }

            return _fusionService.GetAvailableFusionRecipes(buffSystem.ActiveBuffs, buffSystem.Pool);
        }

        /// <summary>T78 返回当前全部可融合配方的付费评估快照（含当前递增星尘定价与星尘是否充足判定）。</summary>
        public IReadOnlyList<ShopBuffFusionRecipeEvaluation> GetAvailableFusionEvaluations(
            int currency,
            BuffSystem buffSystem)
        {
            if (buffSystem == null)
            {
                return Array.Empty<ShopBuffFusionRecipeEvaluation>();
            }

            IReadOnlyList<BuffDefinition> available = _fusionService.GetAvailableFusionRecipes(
                buffSystem.ActiveBuffs,
                buffSystem.Pool);
            if (available.Count == 0)
            {
                return Array.Empty<ShopBuffFusionRecipeEvaluation>();
            }

            var evaluations = new ShopBuffFusionRecipeEvaluation[available.Count];
            for (int i = 0; i < available.Count; i++)
            {
                evaluations[i] = _fusionService.EvaluateRecipe(
                    available[i].BuffId,
                    currency,
                    buffSystem.ActiveBuffs,
                    buffSystem.Pool,
                    isFree: false);
            }

            return Array.AsReadOnly(evaluations);
        }

        /// <summary>
        /// T78 在商店中执行付费 Buff 融合：校验星尘、扣减星尘、递增本局融合次数，
        /// 并将前置 2★ 替换为目标 FusionEx 写入 <see cref="BuffSystem"/>（自动触发共鸣阈值检查）。
        /// </summary>
        public ShopBuffFusionResult TryFuseBuff(
            string targetFusionBuffId,
            ref int currency,
            BuffSystem buffSystem)
        {
            if (buffSystem == null)
            {
                return new ShopBuffFusionResult(
                    success: false,
                    failureKind: ShopBuffFusionFailureKind.InvalidArguments,
                    message: "当前 Buff 系统未初始化，无法执行融合。",
                    targetRecipe: null,
                    consumedSourceBuffs: Array.Empty<BuffDefinition>(),
                    inheritedSeriesPoints: Array.Empty<BuffSeriesPoint>(),
                    missingSourceBuffIds: Array.Empty<string>(),
                    requiredCost: CurrentFusionCost,
                    currencySpent: 0,
                    remainingCurrency: currency,
                    completedFusionsCount: CompletedFusionsCount,
                    nextFusionCost: CurrentFusionCost,
                    isFreeFusion: false);
            }

            var workingActive = new List<BuffDefinition>(buffSystem.ActiveBuffs);
            int currencyBefore = currency;
            ShopBuffFusionResult result = _fusionService.TryFuse(
                targetFusionBuffId,
                ref currency,
                workingActive,
                buffSystem.Pool,
                isFree: false);

            if (!result.Success)
            {
                return result;
            }

            var consumedIds = new string[result.ConsumedSourceBuffs.Count];
            for (int i = 0; i < result.ConsumedSourceBuffs.Count; i++)
            {
                consumedIds[i] = result.ConsumedSourceBuffs[i].BuffId;
            }

            if (!buffSystem.TryApplyFusionResult(consumedIds, result.TargetRecipe))
            {
                currency = currencyBefore;
                return new ShopBuffFusionResult(
                    success: false,
                    failureKind: ShopBuffFusionFailureKind.InvalidArguments,
                    message: "融合状态回写 BuffSystem 失败，已取消扣款。",
                    targetRecipe: result.TargetRecipe,
                    consumedSourceBuffs: Array.Empty<BuffDefinition>(),
                    inheritedSeriesPoints: result.InheritedSeriesPoints,
                    missingSourceBuffIds: Array.Empty<string>(),
                    requiredCost: result.RequiredCost,
                    currencySpent: 0,
                    remainingCurrency: currency,
                    completedFusionsCount: CompletedFusionsCount,
                    nextFusionCost: CurrentFusionCost,
                    isFreeFusion: false);
            }

            return result;
        }

        /// <summary>判断商品类型是否属于被全渠道硬收口禁止的角色/招募类商品。</summary>
        public static bool IsCharacterOfferKind(string itemKind)
        {
            if (string.IsNullOrWhiteSpace(itemKind))
            {
                return false;
            }

            string normalized = itemKind.Trim();
            return StringComparer.OrdinalIgnoreCase.Equals(normalized, "Character")
                || StringComparer.OrdinalIgnoreCase.Equals(normalized, "Recruit")
                || StringComparer.OrdinalIgnoreCase.Equals(normalized, "Unit")
                || StringComparer.OrdinalIgnoreCase.Equals(normalized, "Sprite");
        }

        private ShopOfferRuntimeState EvaluateOfferInternal(
            ShopItemOfferDefinition offer,
            int currency,
            NarrativeEvaluationContext narrativeContext,
            BuffSystem buffSystem,
            RelicInventory relicInventory,
            RelicCatalog relicCatalog)
        {
            ShopSectionKind section = ClassifySection(offer.ItemKind);
            int stock = GetRemainingStock(offer.OfferId);
            int effectivePrice = ResolveEffectiveOfferPrice(offer, relicCatalog);
            string loreText = ResolveOfferLoreText(offer, section, relicCatalog);

            if (IsCharacterOfferKind(offer.ItemKind))
            {
                CharacterAcquisitionDecision guardDecision = CharacterAcquisitionGuard.Evaluate(
                    CharacterAcquisitionContext.ForShop(),
                    offer.TargetId);
                return new ShopOfferRuntimeState(
                    offer,
                    section,
                    stock,
                    canPurchase: false,
                    failureKind: ShopPurchaseFailureKind.ConditionNotMet,
                    unpurchasableReason: guardDecision.DiagnosticMessage,
                    effectivePrice: effectivePrice,
                    loreText: loreText);
            }

            if (offer.ConditionTags.Count > 0)
            {
                NarrativeConditionResult cond = NarrativeConditionEvaluator.Evaluate(
                    narrativeContext ?? NarrativeEvaluationContext.Empty,
                    offer.ConditionTags);
                if (!cond.IsSatisfied)
                {
                    return new ShopOfferRuntimeState(
                        offer,
                        section,
                        stock,
                        canPurchase: false,
                        failureKind: ShopPurchaseFailureKind.ConditionNotMet,
                        unpurchasableReason: $"未解锁：{cond.PrimaryReason}",
                        effectivePrice: effectivePrice,
                        loreText: loreText);
                }
            }

            if (stock <= 0)
            {
                return new ShopOfferRuntimeState(
                    offer,
                    section,
                    stock,
                    canPurchase: false,
                    failureKind: ShopPurchaseFailureKind.OutOfStock,
                    unpurchasableReason: "已售罄",
                    effectivePrice: effectivePrice,
                    loreText: loreText);
            }

            if (section == ShopSectionKind.Relic && relicInventory != null)
            {
                if (!string.IsNullOrWhiteSpace(offer.TargetId))
                {
                    if (relicInventory.Contains(offer.TargetId))
                    {
                        return new ShopOfferRuntimeState(
                            offer,
                            section,
                            stock,
                            canPurchase: false,
                            failureKind: ShopPurchaseFailureKind.AlreadyOwned,
                            unpurchasableReason: "已达上限（已持有该遗物）",
                            effectivePrice: effectivePrice,
                            loreText: loreText);
                    }
                }
                else if (!HasAnyEligibleRegularRelic(relicCatalog ?? RelicCatalog.Default, relicInventory))
                {
                    return new ShopOfferRuntimeState(
                        offer,
                        section,
                        stock,
                        canPurchase: false,
                        failureKind: ShopPurchaseFailureKind.AlreadyOwned,
                        unpurchasableReason: "已达上限（常规遗物已全部持有）",
                        effectivePrice: effectivePrice,
                        loreText: loreText);
                }
            }

            if (section == ShopSectionKind.Buff && buffSystem != null)
            {
                if (buffSystem.Pool == null || buffSystem.Pool.Count == 0)
                {
                    return new ShopOfferRuntimeState(
                        offer,
                        section,
                        stock,
                        canPurchase: false,
                        failureKind: ShopPurchaseFailureKind.OutOfStock,
                        unpurchasableReason: "当前暂无可用 Buff",
                        effectivePrice: effectivePrice,
                        loreText: loreText);
                }

                if (!string.IsNullOrWhiteSpace(offer.TargetId))
                {
                    if (!buffSystem.TryGetPoolBuff(offer.TargetId, out BuffDefinition buffDef))
                    {
                        return new ShopOfferRuntimeState(
                            offer,
                            section,
                            stock,
                            canPurchase: false,
                            failureKind: ShopPurchaseFailureKind.OfferNotFound,
                            unpurchasableReason: "当前暂无可用 Buff（模组未在当前池中）",
                            effectivePrice: effectivePrice,
                            loreText: loreText);
                    }

                    if (buffDef.MaxStacks > 0
                        && buffSystem.GetStackCount(buffDef.BuffId) >= buffDef.MaxStacks)
                    {
                        return new ShopOfferRuntimeState(
                            offer,
                            section,
                            stock,
                            canPurchase: false,
                            failureKind: ShopPurchaseFailureKind.StackCapReached,
                            unpurchasableReason: $"已达上限（{buffDef.DisplayName} 已满 {buffDef.MaxStacks} 层）",
                            effectivePrice: effectivePrice,
                            loreText: loreText);
                    }
                }
                else if (!HasAnyEligibleBuff(buffSystem))
                {
                    return new ShopOfferRuntimeState(
                        offer,
                        section,
                        stock,
                        canPurchase: false,
                        failureKind: ShopPurchaseFailureKind.StackCapReached,
                        unpurchasableReason: "已达上限（全部战术模组已满层）",
                        effectivePrice: effectivePrice,
                        loreText: loreText);
                }
            }

            if (currency < effectivePrice)
            {
                return new ShopOfferRuntimeState(
                    offer,
                    section,
                    stock,
                    canPurchase: false,
                    failureKind: ShopPurchaseFailureKind.InsufficientCurrency,
                    unpurchasableReason: $"金币不足（需要 {effectivePrice}，当前 {currency}）",
                    effectivePrice: effectivePrice,
                    loreText: loreText);
            }

            return new ShopOfferRuntimeState(
                offer,
                section,
                stock,
                canPurchase: true,
                failureKind: ShopPurchaseFailureKind.None,
                unpurchasableReason: string.Empty,
                effectivePrice: effectivePrice,
                loreText: loreText);
        }

        private static string ResolveOfferLoreText(
            ShopItemOfferDefinition offer,
            ShopSectionKind section,
            RelicCatalog relicCatalog)
        {
            if (!string.IsNullOrWhiteSpace(offer.LoreText))
            {
                return offer.LoreText;
            }

            if (section == ShopSectionKind.Relic && !string.IsNullOrWhiteSpace(offer.TargetId))
            {
                RelicCatalog catalog = relicCatalog ?? RelicCatalog.Default;
                if (catalog.TryGetById(offer.TargetId, out RelicDefinition relic))
                {
                    return relic.LoreText;
                }
            }

            return string.Empty;
        }

        private static bool HasAnyEligibleBuff(BuffSystem buffSystem)
        {
            if (buffSystem == null || buffSystem.Pool == null || buffSystem.Pool.Count == 0)
            {
                return false;
            }

            IReadOnlyList<BuffDefinition> pool = buffSystem.Pool;
            for (int i = 0; i < pool.Count; i++)
            {
                BuffDefinition def = pool[i];
                if (BuffCatalog.IsEligibleForStandardPool(def)
                    && (def.MaxStacks <= 0 || buffSystem.GetStackCount(def.BuffId) < def.MaxStacks))
                {
                    return true;
                }
            }

            return false;
        }

        private static BuffDefinition PickEligibleRandomBuff(BuffSystem buffSystem, IRandomSource random)
        {
            if (buffSystem == null || buffSystem.Pool == null || buffSystem.Pool.Count == 0)
            {
                return null;
            }

            var eligible = new List<BuffDefinition>();
            IReadOnlyList<BuffDefinition> pool = buffSystem.Pool;
            for (int i = 0; i < pool.Count; i++)
            {
                BuffDefinition def = pool[i];
                if (BuffCatalog.IsEligibleForStandardPool(def)
                    && (def.MaxStacks <= 0 || buffSystem.GetStackCount(def.BuffId) < def.MaxStacks))
                {
                    eligible.Add(def);
                }
            }

            if (eligible.Count == 0)
            {
                return null;
            }

            int pickIdx = random != null && eligible.Count > 1
                ? random.NextInclusive(0, eligible.Count - 1)
                : 0;
            return eligible[pickIdx];
        }

        private static bool HasAnyEligibleRegularRelic(RelicCatalog catalog, RelicInventory relicInventory)
        {
            if (catalog == null)
            {
                return false;
            }

            IReadOnlyList<RelicDefinition> unowned = catalog.GetUnowned(relicInventory?.OwnedRelicIds);
            for (int i = 0; i < unowned.Count; i++)
            {
                RelicDefinition relic = unowned[i];
                if (relic != null && (relic.Rarity == RarityTier.OneStar || relic.Rarity == RarityTier.TwoStar))
                {
                    return true;
                }
            }

            return false;
        }

        private RelicDefinition PickEligibleRandomRegularRelic(
            RelicCatalog catalog,
            RelicInventory relicInventory,
            IRandomSource random,
            int seedHint)
        {
            if (catalog == null)
            {
                return null;
            }

            IReadOnlyList<RelicDefinition> unowned = catalog.GetUnowned(relicInventory?.OwnedRelicIds);
            var eligible = new List<RelicDefinition>();
            for (int i = 0; i < unowned.Count; i++)
            {
                RelicDefinition relic = unowned[i];
                if (relic != null && (relic.Rarity == RarityTier.OneStar || relic.Rarity == RarityTier.TwoStar))
                {
                    eligible.Add(relic);
                }
            }

            if (eligible.Count == 0)
            {
                return null;
            }

            IRandomSource effectiveRandom = random ?? new SeededRandomSource(Math.Max(1, seedHint + (_refreshCount * 31) + 17));
            int pickIdx = eligible.Count > 1
                ? effectiveRandom.NextInclusive(0, eligible.Count - 1)
                : 0;
            return eligible[pickIdx];
        }

        private ShopItemOfferDefinition FindOffer(string offerId)
        {
            if (string.IsNullOrWhiteSpace(offerId))
            {
                return null;
            }

            string trimmed = offerId.Trim();
            for (int i = 0; i < _activeOffers.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_activeOffers[i].OfferId, trimmed))
                {
                    return _activeOffers[i];
                }
            }

            return null;
        }

        private void ResetStocks()
        {
            _remainingStock.Clear();
            for (int i = 0; i < _activeOffers.Count; i++)
            {
                _remainingStock[_activeOffers[i].OfferId] = _activeOffers[i].Stock;
            }
        }
    }
}
