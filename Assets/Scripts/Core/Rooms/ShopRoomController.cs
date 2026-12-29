using System;
using System.Collections.Generic;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;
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
    /// 单个商店货品的运行态视图快照（含分区、剩余库存、可购判定与中文不可购提示）。
    /// </summary>
    public sealed class ShopOfferRuntimeState
    {
        public ShopItemOfferDefinition Definition { get; }
        public ShopSectionKind Section { get; }
        public int RemainingStock { get; }
        public bool CanPurchase { get; }
        public ShopPurchaseFailureKind FailureKind { get; }
        public string UnpurchasableReason { get; }

        public ShopOfferRuntimeState(
            ShopItemOfferDefinition definition,
            ShopSectionKind section,
            int remainingStock,
            bool canPurchase,
            ShopPurchaseFailureKind failureKind,
            string unpurchasableReason)
        {
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
            Section = section;
            RemainingStock = Math.Max(0, remainingStock);
            CanPurchase = canPurchase;
            FailureKind = failureKind;
            UnpurchasableReason = unpurchasableReason ?? string.Empty;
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
    /// T49 商店房间纯 C# 核心控制器（零 UnityEngine 依赖）：
    /// - 支持刷新递增成本（BaseRefreshCost + RefreshCount * RefreshCostIncrement）；
    /// - 支持分区展示（遗物 / 词条与祝福 / 回血维修）；
    /// - 提供清晰的不可购原因判定（“金币不足”、“已售罄”、“已达上限”、条件未满足）；
    /// - 结算复用 <see cref="CombatEffectExecutor"/>、<see cref="BuffSystem"/> 与 <see cref="RelicInventory"/>。
    /// </summary>
    public sealed class ShopRoomController
    {
        public const int DefaultRefreshCostIncrement = 15;
        public const double DefaultHealPackRatio = 0.30;

        private readonly RoomDefinition _room;
        private readonly ShopRoomPayload _payload;
        private readonly int _refreshCostIncrement;
        private readonly Dictionary<string, int> _remainingStock = new Dictionary<string, int>(StringComparer.Ordinal);
        private int _refreshCount;

        public RoomDefinition Room => _room;
        public ShopRoomPayload Payload => _payload;
        public int BaseRefreshCost => _payload.RefreshCost;
        public int RefreshCostIncrement => _refreshCostIncrement;
        public int RefreshCount => _refreshCount;
        public int CurrentRefreshCost => BaseRefreshCost + (_refreshCount * _refreshCostIncrement);

        public ShopRoomController(RoomDefinition room, int refreshCostIncrement = DefaultRefreshCostIncrement)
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
            ResetStocks();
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
            RelicInventory relicInventory = null)
        {
            ShopItemOfferDefinition offer = FindOffer(offerId);
            if (offer == null)
            {
                return null;
            }

            return EvaluateOfferInternal(offer, currency, narrativeContext, buffSystem, relicInventory);
        }

        /// <summary>获取全部货品运行态列表（保持定义顺序）。</summary>
        public IReadOnlyList<ShopOfferRuntimeState> GetAllOfferStates(
            int currency,
            NarrativeEvaluationContext narrativeContext = null,
            BuffSystem buffSystem = null,
            RelicInventory relicInventory = null)
        {
            IReadOnlyList<ShopItemOfferDefinition> offers = _payload.Offers;
            var result = new ShopOfferRuntimeState[offers.Count];
            for (int i = 0; i < offers.Count; i++)
            {
                result[i] = EvaluateOfferInternal(offers[i], currency, narrativeContext, buffSystem, relicInventory);
            }

            return Array.AsReadOnly(result);
        }

        /// <summary>按指定分区（遗物 / 词条与模组 / 回血与维修）过滤获取货品列表。</summary>
        public IReadOnlyList<ShopOfferRuntimeState> GetOffersBySection(
            ShopSectionKind section,
            int currency,
            NarrativeEvaluationContext narrativeContext = null,
            BuffSystem buffSystem = null,
            RelicInventory relicInventory = null)
        {
            IReadOnlyList<ShopItemOfferDefinition> offers = _payload.Offers;
            var list = new List<ShopOfferRuntimeState>();
            for (int i = 0; i < offers.Count; i++)
            {
                if (ClassifySection(offers[i].ItemKind) == section)
                {
                    list.Add(EvaluateOfferInternal(offers[i], currency, narrativeContext, buffSystem, relicInventory));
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

        /// <summary>执行商店刷新：扣除当前递增刷新费用、递增刷新次数并补满货架库存。</summary>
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

        /// <summary>执行指定货品购买并结算效果。</summary>
        public ShopPurchaseResult TryPurchase(
            string offerId,
            ref int currency,
            IReadOnlyList<ICharacterBase> partyUnits = null,
            NarrativeEvaluationContext narrativeContext = null,
            BuffSystem buffSystem = null,
            RelicInventory relicInventory = null,
            RelicCatalog relicCatalog = null)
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

            ShopOfferRuntimeState state = EvaluateOfferInternal(offer, currency, narrativeContext, buffSystem, relicInventory);
            if (!state.CanPurchase)
            {
                return new ShopPurchaseResult(
                    success: false,
                    failureKind: state.FailureKind,
                    message: state.UnpurchasableReason,
                    currencySpent: 0,
                    remainingCurrency: currency);
            }

            currency -= offer.Price;
            _remainingStock[offer.OfferId] = Math.Max(0, _remainingStock[offer.OfferId] - 1);

            int totalHealed = 0;
            string grantedTargetId = offer.TargetId;
            ShopSectionKind section = ClassifySection(offer.ItemKind);

            if (section == ShopSectionKind.Heal && partyUnits != null)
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
            else if (section == ShopSectionKind.Buff && buffSystem != null && !string.IsNullOrWhiteSpace(offer.TargetId))
            {
                buffSystem.TryGrantBuffDirect(offer.TargetId, out _);
            }
            else if (section == ShopSectionKind.Relic && relicInventory != null && !string.IsNullOrWhiteSpace(offer.TargetId))
            {
                RelicCatalog catalog = relicCatalog ?? RelicCatalog.Default;
                if (catalog.TryGetById(offer.TargetId, out RelicDefinition relic))
                {
                    relicInventory.TryAdd(relic);
                }
            }

            return new ShopPurchaseResult(
                success: true,
                failureKind: ShopPurchaseFailureKind.None,
                message: $"已购买【{offer.DisplayName}】（消耗 {offer.Price} 星尘，剩余 {currency} 星尘）。",
                currencySpent: offer.Price,
                remainingCurrency: currency,
                totalHealed: totalHealed,
                grantedTargetId: grantedTargetId);
        }

        private ShopOfferRuntimeState EvaluateOfferInternal(
            ShopItemOfferDefinition offer,
            int currency,
            NarrativeEvaluationContext narrativeContext,
            BuffSystem buffSystem,
            RelicInventory relicInventory)
        {
            ShopSectionKind section = ClassifySection(offer.ItemKind);
            int stock = GetRemainingStock(offer.OfferId);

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
                        unpurchasableReason: $"未解锁：{cond.PrimaryReason}");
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
                    unpurchasableReason: "已售罄");
            }

            if (section == ShopSectionKind.Relic
                && relicInventory != null
                && !string.IsNullOrWhiteSpace(offer.TargetId)
                && relicInventory.Contains(offer.TargetId))
            {
                return new ShopOfferRuntimeState(
                    offer,
                    section,
                    stock,
                    canPurchase: false,
                    failureKind: ShopPurchaseFailureKind.AlreadyOwned,
                    unpurchasableReason: "已达上限（已持有该遗物）");
            }

            if (section == ShopSectionKind.Buff
                && buffSystem != null
                && !string.IsNullOrWhiteSpace(offer.TargetId)
                && buffSystem.TryGetPoolBuff(offer.TargetId, out BuffDefinition buffDef)
                && buffDef.MaxStacks > 0
                && buffSystem.GetStackCount(buffDef.BuffId) >= buffDef.MaxStacks)
            {
                return new ShopOfferRuntimeState(
                    offer,
                    section,
                    stock,
                    canPurchase: false,
                    failureKind: ShopPurchaseFailureKind.StackCapReached,
                    unpurchasableReason: $"已达上限（{buffDef.DisplayName} 已满 {buffDef.MaxStacks} 层）");
            }

            if (currency < offer.Price)
            {
                return new ShopOfferRuntimeState(
                    offer,
                    section,
                    stock,
                    canPurchase: false,
                    failureKind: ShopPurchaseFailureKind.InsufficientCurrency,
                    unpurchasableReason: $"金币不足（需要 {offer.Price}，当前 {currency}）");
            }

            return new ShopOfferRuntimeState(
                offer,
                section,
                stock,
                canPurchase: true,
                failureKind: ShopPurchaseFailureKind.None,
                unpurchasableReason: string.Empty);
        }

        private ShopItemOfferDefinition FindOffer(string offerId)
        {
            if (string.IsNullOrWhiteSpace(offerId))
            {
                return null;
            }

            string trimmed = offerId.Trim();
            IReadOnlyList<ShopItemOfferDefinition> offers = _payload.Offers;
            for (int i = 0; i < offers.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(offers[i].OfferId, trimmed))
                {
                    return offers[i];
                }
            }

            return null;
        }

        private void ResetStocks()
        {
            _remainingStock.Clear();
            IReadOnlyList<ShopItemOfferDefinition> offers = _payload.Offers;
            for (int i = 0; i < offers.Count; i++)
            {
                _remainingStock[offers[i].OfferId] = offers[i].Stock;
            }
        }
    }
}
