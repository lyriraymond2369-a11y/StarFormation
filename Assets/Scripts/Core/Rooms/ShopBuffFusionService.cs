using System;
using System.Collections.Generic;
using StarGrid.Core.Buff;

namespace StarGrid.Core.Rooms
{
    /// <summary>
    /// 商店付费 Buff 融合失败原因分类（纯 C#，零 UnityEngine 依赖）。
    /// </summary>
    public enum ShopBuffFusionFailureKind
    {
        None = 0,
        InvalidArguments = 1,
        RecipeNotFound = 2,
        InvalidRecipe = 3,
        AlreadyOwned = 4,
        MissingPrerequisites = 5,
        InsufficientCurrency = 6,
        SeriesPointsMismatch = 7
    }

    /// <summary>
    /// 单个商店融合 EX 配方在当前局内状态下的只读评估快照（供商店融合页预览与按钮状态判定）。
    /// </summary>
    public sealed class ShopBuffFusionRecipeEvaluation
    {
        public BuffDefinition Recipe { get; }
        public bool CanFuse { get; }
        public ShopBuffFusionFailureKind FailureKind { get; }
        public string Reason { get; }
        public int Cost { get; }
        public IReadOnlyList<string> MissingSourceBuffIds { get; }
        public IReadOnlyList<BuffSeriesPoint> InheritedSeriesPoints { get; }

        public ShopBuffFusionRecipeEvaluation(
            BuffDefinition recipe,
            bool canFuse,
            ShopBuffFusionFailureKind failureKind,
            string reason,
            int cost,
            IReadOnlyList<string> missingSourceBuffIds = null,
            IReadOnlyList<BuffSeriesPoint> inheritedSeriesPoints = null)
        {
            Recipe = recipe;
            CanFuse = canFuse;
            FailureKind = failureKind;
            Reason = reason ?? string.Empty;
            Cost = Math.Max(0, cost);
            MissingSourceBuffIds = missingSourceBuffIds ?? Array.Empty<string>();
            InheritedSeriesPoints = inheritedSeriesPoints ?? Array.Empty<BuffSeriesPoint>();
        }
    }

    /// <summary>
    /// 商店付费 Buff 融合执行结果快照（不可变只读）。
    /// </summary>
    public sealed class ShopBuffFusionResult
    {
        public bool Success { get; }
        public ShopBuffFusionFailureKind FailureKind { get; }
        public string Message { get; }
        public BuffDefinition TargetRecipe { get; }
        public IReadOnlyList<BuffDefinition> ConsumedSourceBuffs { get; }
        public IReadOnlyList<BuffSeriesPoint> InheritedSeriesPoints { get; }
        public IReadOnlyList<string> MissingSourceBuffIds { get; }
        public int RequiredCost { get; }
        public int CurrencySpent { get; }
        public int RemainingCurrency { get; }
        public int CompletedFusionsCount { get; }
        public int NextFusionCost { get; }
        public bool IsFreeFusion { get; }

        public ShopBuffFusionResult(
            bool success,
            ShopBuffFusionFailureKind failureKind,
            string message,
            BuffDefinition targetRecipe,
            IReadOnlyList<BuffDefinition> consumedSourceBuffs,
            IReadOnlyList<BuffSeriesPoint> inheritedSeriesPoints,
            IReadOnlyList<string> missingSourceBuffIds,
            int requiredCost,
            int currencySpent,
            int remainingCurrency,
            int completedFusionsCount,
            int nextFusionCost,
            bool isFreeFusion = false)
        {
            Success = success;
            FailureKind = failureKind;
            Message = message ?? string.Empty;
            TargetRecipe = targetRecipe;
            ConsumedSourceBuffs = consumedSourceBuffs ?? Array.Empty<BuffDefinition>();
            InheritedSeriesPoints = inheritedSeriesPoints ?? Array.Empty<BuffSeriesPoint>();
            MissingSourceBuffIds = missingSourceBuffIds ?? Array.Empty<string>();
            RequiredCost = Math.Max(0, requiredCost);
            CurrencySpent = Math.Max(0, currencySpent);
            RemainingCurrency = remainingCurrency;
            CompletedFusionsCount = Math.Max(0, completedFusionsCount);
            NextFusionCost = Math.Max(0, nextFusionCost);
            IsFreeFusion = isFreeFusion;
        }
    }

    /// <summary>
    /// T69 商店付费 Buff 融合核心服务（纯 C#，零 UnityEngine 依赖）：
    /// - 扫描 Buff 池筛出全部 <see cref="BuffTier.FusionEx"/> 且 <see cref="BuffSourceChannel.ShopFusion"/> 的融合配方；
    /// - 依据玩家当前已持有 Buff 筛选已集齐前置 2★ 且尚未重复持有的可融合配方；
    /// - 按本局已完成融合次数计算线性递增定价（默认 120 星尘起，每次 +60 星尘）；
    /// - 原子化执行星尘扣减、前置 2★ 移除、<see cref="BuffResonanceCalculator.MergeSeriesPoints"/> 无损点数继承校验与 EX 入池。
    /// </summary>
    public sealed class ShopBuffFusionService
    {
        /// <summary>首次商店 Buff 融合默认基础售价（星尘）。</summary>
        public const int DefaultBaseFusionCost = 120;

        /// <summary>每完成 1 次商店融合后，下一次融合的默认递增星尘成本。</summary>
        public const int DefaultFusionCostIncrement = 60;

        private readonly int _baseFusionCost;
        private readonly int _fusionCostIncrement;
        private int _completedFusionsCount;

        public int BaseFusionCost => _baseFusionCost;
        public int FusionCostIncrement => _fusionCostIncrement;
        public int CompletedFusionsCount => _completedFusionsCount;
        public int CurrentFusionCost => CalculateFusionCost(_completedFusionsCount);

        public ShopBuffFusionService(
            int baseFusionCost = DefaultBaseFusionCost,
            int fusionCostIncrement = DefaultFusionCostIncrement,
            int initialCompletedFusionsCount = 0)
        {
            if (baseFusionCost < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(baseFusionCost),
                    baseFusionCost,
                    "BaseFusionCost cannot be negative.");
            }

            if (fusionCostIncrement < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(fusionCostIncrement),
                    fusionCostIncrement,
                    "FusionCostIncrement cannot be negative.");
            }

            if (initialCompletedFusionsCount < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(initialCompletedFusionsCount),
                    initialCompletedFusionsCount,
                    "InitialCompletedFusionsCount cannot be negative.");
            }

            _baseFusionCost = baseFusionCost;
            _fusionCostIncrement = fusionCostIncrement;
            _completedFusionsCount = initialCompletedFusionsCount;
        }

        /// <summary>判定单个 <see cref="BuffDefinition"/> 是否为合法的商店融合 EX 配方。</summary>
        public static bool IsShopFusionRecipe(BuffDefinition buff)
        {
            return buff != null
                && buff.Tier == BuffTier.FusionEx
                && buff.SourceChannel == BuffSourceChannel.ShopFusion
                && buff.SourceBuffIds != null
                && buff.SourceBuffIds.Count >= 2;
        }

        /// <summary>
        /// 扫描传入 Buff 池，筛出全部 <see cref="BuffTier.FusionEx"/> 且 <see cref="BuffSourceChannel.ShopFusion"/> 的配方（按原序去重）。
        /// </summary>
        public IReadOnlyList<BuffDefinition> GetAllFusionRecipes(IEnumerable<BuffDefinition> allBuffs)
        {
            if (allBuffs == null)
            {
                return Array.Empty<BuffDefinition>();
            }

            var recipes = new List<BuffDefinition>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (BuffDefinition buff in allBuffs)
            {
                if (!IsShopFusionRecipe(buff))
                {
                    continue;
                }

                if (seenIds.Add(buff.BuffId))
                {
                    recipes.Add(buff);
                }
            }

            return recipes.Count == 0
                ? Array.Empty<BuffDefinition>()
                : Array.AsReadOnly(recipes.ToArray());
        }

        /// <summary>
        /// 返回玩家当前已集齐全部前置来源 Buff（如两张前置 2★）且尚未重复拥有的可融合配方列表。
        /// </summary>
        public IReadOnlyList<BuffDefinition> GetAvailableFusionRecipes(
            IEnumerable<string> activeBuffIds,
            IEnumerable<BuffDefinition> allBuffs)
        {
            if (activeBuffIds == null || allBuffs == null)
            {
                return Array.Empty<BuffDefinition>();
            }

            var ownedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (string rawId in activeBuffIds)
            {
                if (!string.IsNullOrWhiteSpace(rawId))
                {
                    ownedIds.Add(rawId.Trim());
                }
            }

            if (ownedIds.Count < 2)
            {
                return Array.Empty<BuffDefinition>();
            }

            IReadOnlyList<BuffDefinition> allRecipes = GetAllFusionRecipes(allBuffs);
            if (allRecipes.Count == 0)
            {
                return Array.Empty<BuffDefinition>();
            }

            var available = new List<BuffDefinition>();
            for (int i = 0; i < allRecipes.Count; i++)
            {
                BuffDefinition recipe = allRecipes[i];
                if (ownedIds.Contains(recipe.BuffId))
                {
                    continue;
                }

                bool hasAllSources = true;
                IReadOnlyList<string> sourceIds = recipe.SourceBuffIds;
                for (int s = 0; s < sourceIds.Count; s++)
                {
                    if (!ownedIds.Contains(sourceIds[s]))
                    {
                        hasAllSources = false;
                        break;
                    }
                }

                if (hasAllSources)
                {
                    available.Add(recipe);
                }
            }

            return available.Count == 0
                ? Array.Empty<BuffDefinition>()
                : Array.AsReadOnly(available.ToArray());
        }

        /// <summary>
        /// 便捷重载：依据玩家当前已持有 <see cref="BuffDefinition"/> 集合返回可融合配方列表。
        /// </summary>
        public IReadOnlyList<BuffDefinition> GetAvailableFusionRecipes(
            IEnumerable<BuffDefinition> activeBuffs,
            IEnumerable<BuffDefinition> allBuffs)
        {
            if (activeBuffs == null || allBuffs == null)
            {
                return Array.Empty<BuffDefinition>();
            }

            var activeIds = new List<string>();
            foreach (BuffDefinition buff in activeBuffs)
            {
                if (buff != null && !string.IsNullOrWhiteSpace(buff.BuffId))
                {
                    activeIds.Add(buff.BuffId);
                }
            }

            return GetAvailableFusionRecipes(activeIds, allBuffs);
        }

        /// <summary>
        /// 按本局已完成融合次数计算本次融合星尘定价（BaseFusionCost + completedFusionsCount * FusionCostIncrement）。
        /// </summary>
        public int CalculateFusionCost(int completedFusionsCount)
        {
            if (completedFusionsCount < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(completedFusionsCount),
                    completedFusionsCount,
                    "CompletedFusionsCount cannot be negative.");
            }

            long cost = (long)_baseFusionCost + ((long)completedFusionsCount * _fusionCostIncrement);
            return cost > int.MaxValue ? int.MaxValue : (int)cost;
        }

        /// <summary>重置本局已完成融合次数为 0。</summary>
        public void ResetCompletedFusionsCount()
        {
            _completedFusionsCount = 0;
        }

        /// <summary>
        /// 只读评估指定目标融合配方在当前星尘与持有 Buff 状态下的可执行性与原因（不修改任何状态，不抛异常）。
        /// 当 <paramref name="isFree"/> 为 true 时（休整区免费融合），费用视为 0 且跳过星尘校验。
        /// </summary>
        public ShopBuffFusionRecipeEvaluation EvaluateRecipe(
            string targetFusionBuffId,
            int currency,
            IEnumerable<BuffDefinition> activeBuffs,
            IEnumerable<BuffDefinition> allBuffs,
            bool isFree = false)
        {
            int requiredCost = isFree ? 0 : CurrentFusionCost;

            try
            {
                if (string.IsNullOrWhiteSpace(targetFusionBuffId))
                {
                    return new ShopBuffFusionRecipeEvaluation(
                        recipe: null,
                        canFuse: false,
                        failureKind: ShopBuffFusionFailureKind.InvalidArguments,
                        reason: "融合目标 Buff ID 不能为空。",
                        cost: requiredCost);
                }

                if (activeBuffs == null)
                {
                    return new ShopBuffFusionRecipeEvaluation(
                        recipe: null,
                        canFuse: false,
                        failureKind: ShopBuffFusionFailureKind.InvalidArguments,
                        reason: "当前持有 Buff 列表不能为空。",
                        cost: requiredCost);
                }

                if (allBuffs == null)
                {
                    return new ShopBuffFusionRecipeEvaluation(
                        recipe: null,
                        canFuse: false,
                        failureKind: ShopBuffFusionFailureKind.InvalidArguments,
                        reason: "Buff 总池不能为空。",
                        cost: requiredCost);
                }

                string trimmedId = targetFusionBuffId.Trim();
                BuffDefinition recipe = FindBuffById(allBuffs, trimmedId);
                if (recipe == null)
                {
                    return new ShopBuffFusionRecipeEvaluation(
                        recipe: null,
                        canFuse: false,
                        failureKind: ShopBuffFusionFailureKind.RecipeNotFound,
                        reason: $"未在 Buff 池中找到融合配方：{trimmedId}",
                        cost: requiredCost);
                }

                var activeSnapshot = new List<BuffDefinition>();
                foreach (BuffDefinition item in activeBuffs)
                {
                    activeSnapshot.Add(item);
                }

                return EvaluateRecipeCore(recipe, currency, activeSnapshot, requiredCost, isFree, out _, out _);
            }
            catch (Exception ex)
            {
                return new ShopBuffFusionRecipeEvaluation(
                    recipe: null,
                    canFuse: false,
                    failureKind: ShopBuffFusionFailureKind.InvalidArguments,
                    reason: $"融合配方评估异常：{ex.Message}",
                    cost: requiredCost);
            }
        }

        /// <summary>
        /// T78 休整区免费融合只读评估便捷入口（费用固定为 0，不校验星尘）。
        /// </summary>
        public ShopBuffFusionRecipeEvaluation EvaluateRecipeFree(
            string targetFusionBuffId,
            IEnumerable<BuffDefinition> activeBuffs,
            IEnumerable<BuffDefinition> allBuffs)
        {
            return EvaluateRecipe(targetFusionBuffId, currency: 0, activeBuffs, allBuffs, isFree: true);
        }

        /// <summary>
        /// 按目标融合 EX Buff ID 执行 Buff 融合：
        /// - <paramref name="isFree"/> == false（商店付费融合）：校验并扣减星尘、移除 2 张前置 2★、加入目标 FusionEx 并递增本局已完成融合次数；
        /// - <paramref name="isFree"/> == true（休整区免费融合）：免扣星尘、不递增已完成融合次数，同样移除 2 张前置 2★、校验点数无损继承并加入目标 FusionEx。
        /// </summary>
        public ShopBuffFusionResult TryFuse(
            string targetFusionBuffId,
            ref int currency,
            IList<BuffDefinition> activeBuffs,
            IEnumerable<BuffDefinition> allBuffs,
            bool isFree = false)
        {
            int requiredCost = isFree ? 0 : CurrentFusionCost;

            try
            {
                if (string.IsNullOrWhiteSpace(targetFusionBuffId))
                {
                    return CreateFailureResult(
                        ShopBuffFusionFailureKind.InvalidArguments,
                        "融合目标 Buff ID 不能为空。",
                        recipe: null,
                        requiredCost: requiredCost,
                        currency: currency,
                        isFreeFusion: isFree);
                }

                if (allBuffs == null)
                {
                    return CreateFailureResult(
                        ShopBuffFusionFailureKind.InvalidArguments,
                        "Buff 总池不能为空。",
                        recipe: null,
                        requiredCost: requiredCost,
                        currency: currency,
                        isFreeFusion: isFree);
                }

                string trimmedId = targetFusionBuffId.Trim();
                BuffDefinition recipe = FindBuffById(allBuffs, trimmedId);
                if (recipe == null)
                {
                    return CreateFailureResult(
                        ShopBuffFusionFailureKind.RecipeNotFound,
                        $"未在 Buff 池中找到融合配方：{trimmedId}",
                        recipe: null,
                        requiredCost: requiredCost,
                        currency: currency,
                        isFreeFusion: isFree);
                }

                return ExecuteFuseCore(recipe, ref currency, activeBuffs, requiredCost, isFree);
            }
            catch (Exception ex)
            {
                return CreateFailureResult(
                    ShopBuffFusionFailureKind.InvalidArguments,
                    $"融合执行失败：{ex.Message}",
                    recipe: null,
                    requiredCost: requiredCost,
                    currency: currency,
                    isFreeFusion: isFree);
            }
        }

        /// <summary>
        /// 便捷重载：直接传入目标 <see cref="BuffDefinition"/> 执行 Buff 融合（支持付费/免费模式）。
        /// </summary>
        public ShopBuffFusionResult TryFuse(
            BuffDefinition targetRecipe,
            ref int currency,
            IList<BuffDefinition> activeBuffs,
            IEnumerable<BuffDefinition> allBuffs = null,
            bool isFree = false)
        {
            int requiredCost = isFree ? 0 : CurrentFusionCost;

            try
            {
                if (targetRecipe == null)
                {
                    return CreateFailureResult(
                        ShopBuffFusionFailureKind.RecipeNotFound,
                        "目标融合配方不能为空。",
                        recipe: null,
                        requiredCost: requiredCost,
                        currency: currency,
                        isFreeFusion: isFree);
                }

                BuffDefinition resolvedRecipe = targetRecipe;
                if (allBuffs != null)
                {
                    resolvedRecipe = FindBuffById(allBuffs, targetRecipe.BuffId);
                    if (resolvedRecipe == null)
                    {
                        return CreateFailureResult(
                            ShopBuffFusionFailureKind.RecipeNotFound,
                            $"未在 Buff 池中找到融合配方：{targetRecipe.BuffId}",
                            recipe: null,
                            requiredCost: requiredCost,
                            currency: currency,
                            isFreeFusion: isFree);
                    }
                }

                return ExecuteFuseCore(resolvedRecipe, ref currency, activeBuffs, requiredCost, isFree);
            }
            catch (Exception ex)
            {
                return CreateFailureResult(
                    ShopBuffFusionFailureKind.InvalidArguments,
                    $"融合执行失败：{ex.Message}",
                    recipe: targetRecipe,
                    requiredCost: requiredCost,
                    currency: currency,
                    isFreeFusion: isFree);
            }
        }

        /// <summary>
        /// T78 休整区免费融合入口（按目标配方 ID）：免扣星尘、不递增商店融合次数，
        /// 仍严格执行前置 2★ 消耗、目标 FusionEx 入池与 <see cref="BuffResonanceCalculator.MergeSeriesPoints"/> 无损点数校验。
        /// </summary>
        public ShopBuffFusionResult TryFuseFree(
            string targetFusionBuffId,
            IList<BuffDefinition> activeBuffs,
            IEnumerable<BuffDefinition> allBuffs)
        {
            int unusedCurrency = 0;
            return TryFuse(targetFusionBuffId, ref unusedCurrency, activeBuffs, allBuffs, isFree: true);
        }

        /// <summary>
        /// T78 休整区免费融合入口（按目标 <see cref="BuffDefinition"/>）：免扣星尘、不递增商店融合次数。
        /// </summary>
        public ShopBuffFusionResult TryFuseFree(
            BuffDefinition targetRecipe,
            IList<BuffDefinition> activeBuffs,
            IEnumerable<BuffDefinition> allBuffs = null)
        {
            int unusedCurrency = 0;
            return TryFuse(targetRecipe, ref unusedCurrency, activeBuffs, allBuffs, isFree: true);
        }

        private ShopBuffFusionResult ExecuteFuseCore(
            BuffDefinition recipe,
            ref int currency,
            IList<BuffDefinition> activeBuffs,
            int requiredCost,
            bool isFree)
        {
            if (activeBuffs == null)
            {
                return CreateFailureResult(
                    ShopBuffFusionFailureKind.InvalidArguments,
                    "当前持有 Buff 列表不能为空。",
                    recipe: recipe,
                    requiredCost: requiredCost,
                    currency: currency,
                    isFreeFusion: isFree);
            }

            if (activeBuffs.IsReadOnly)
            {
                return CreateFailureResult(
                    ShopBuffFusionFailureKind.InvalidArguments,
                    "当前持有 Buff 列表为只读，无法执行融合替换。",
                    recipe: recipe,
                    requiredCost: requiredCost,
                    currency: currency,
                    isFreeFusion: isFree);
            }

            ShopBuffFusionRecipeEvaluation evaluation = EvaluateRecipeCore(
                recipe,
                currency,
                activeBuffs,
                requiredCost,
                isFree,
                out List<int> matchedIndices,
                out List<BuffDefinition> matchedSources);

            if (!evaluation.CanFuse)
            {
                return CreateFailureResult(
                    evaluation.FailureKind,
                    evaluation.Reason,
                    recipe: recipe,
                    requiredCost: evaluation.Cost,
                    currency: currency,
                    missingSourceBuffIds: evaluation.MissingSourceBuffIds,
                    inheritedSeriesPoints: evaluation.InheritedSeriesPoints,
                    isFreeFusion: isFree);
            }

            // 全部校验通过后再执行原子化移除前置与加入融合 EX
            matchedIndices.Sort();
            for (int i = matchedIndices.Count - 1; i >= 0; i--)
            {
                activeBuffs.RemoveAt(matchedIndices[i]);
            }

            activeBuffs.Add(recipe);

            int spent = 0;
            if (!isFree)
            {
                spent = requiredCost;
                currency -= requiredCost;
                _completedFusionsCount++;
            }

            int nextCost = CalculateFusionCost(_completedFusionsCount);
            string recipeLabel = FormatBuffLabel(recipe);
            string successMessage = isFree
                ? $"免费融合获得 EX Buff【{recipeLabel}】（不消耗星尘，商店融合次数保持 {_completedFusionsCount} 次）。"
                : $"成功融合获得 EX Buff【{recipeLabel}】（消耗 {requiredCost} 星尘，剩余 {currency} 星尘，下次融合费用 {nextCost} 星尘）。";

            return new ShopBuffFusionResult(
                success: true,
                failureKind: ShopBuffFusionFailureKind.None,
                message: successMessage,
                targetRecipe: recipe,
                consumedSourceBuffs: Array.AsReadOnly(matchedSources.ToArray()),
                inheritedSeriesPoints: evaluation.InheritedSeriesPoints,
                missingSourceBuffIds: Array.Empty<string>(),
                requiredCost: isFree ? 0 : requiredCost,
                currencySpent: spent,
                remainingCurrency: currency,
                completedFusionsCount: _completedFusionsCount,
                nextFusionCost: nextCost,
                isFreeFusion: isFree);
        }

        private ShopBuffFusionRecipeEvaluation EvaluateRecipeCore(
            BuffDefinition recipe,
            int currency,
            IList<BuffDefinition> activeBuffs,
            int requiredCost,
            bool isFree,
            out List<int> matchedIndices,
            out List<BuffDefinition> matchedSources)
        {
            matchedIndices = null;
            matchedSources = null;

            int effectiveCost = isFree ? 0 : requiredCost;
            string recipeLabel = FormatBuffLabel(recipe);
            if (!IsShopFusionRecipe(recipe))
            {
                return new ShopBuffFusionRecipeEvaluation(
                    recipe: recipe,
                    canFuse: false,
                    failureKind: ShopBuffFusionFailureKind.InvalidRecipe,
                    reason: $"目标 Buff【{recipeLabel}】不是合法的商店融合 EX 配方。",
                    cost: effectiveCost);
            }

            // 1. 禁止重复拥有目标 FusionEx
            for (int i = 0; i < activeBuffs.Count; i++)
            {
                BuffDefinition owned = activeBuffs[i];
                if (owned != null && StringComparer.Ordinal.Equals(owned.BuffId, recipe.BuffId))
                {
                    return new ShopBuffFusionRecipeEvaluation(
                        recipe: recipe,
                        canFuse: false,
                        failureKind: ShopBuffFusionFailureKind.AlreadyOwned,
                        reason: $"已持有融合 EX【{recipeLabel}】，不可重复融合。",
                        cost: effectiveCost);
                }
            }

            // 2. 校验持有全部前置 sourceBuffIds
            IReadOnlyList<string> requiredSourceIds = recipe.SourceBuffIds;
            var missingIds = new List<string>();
            var indices = new List<int>(requiredSourceIds.Count);
            var sources = new List<BuffDefinition>(requiredSourceIds.Count);

            for (int s = 0; s < requiredSourceIds.Count; s++)
            {
                string sourceId = requiredSourceIds[s];
                int foundIndex = FindFirstActiveBuffIndex(activeBuffs, sourceId);
                if (foundIndex < 0)
                {
                    missingIds.Add(sourceId);
                }
                else
                {
                    indices.Add(foundIndex);
                    sources.Add(activeBuffs[foundIndex]);
                }
            }

            if (missingIds.Count > 0)
            {
                return new ShopBuffFusionRecipeEvaluation(
                    recipe: recipe,
                    canFuse: false,
                    failureKind: ShopBuffFusionFailureKind.MissingPrerequisites,
                    reason: $"缺少融合前置 Buff：{string.Join("、", missingIds)}，无法融合【{recipeLabel}】。",
                    cost: effectiveCost,
                    missingSourceBuffIds: Array.AsReadOnly(missingIds.ToArray()));
            }

            // 3. 通过 BuffResonanceCalculator.MergeSeriesPoints 校验继承点数无损一致（如 1 + 1 = 2）
            IReadOnlyList<BuffSeriesPoint> mergedPoints = MergeAllSourceSeriesPoints(sources);
            if (!AreSeriesPointsEquivalent(mergedPoints, recipe.SeriesPoints))
            {
                return new ShopBuffFusionRecipeEvaluation(
                    recipe: recipe,
                    canFuse: false,
                    failureKind: ShopBuffFusionFailureKind.SeriesPointsMismatch,
                    reason: $"融合目标【{recipeLabel}】的系列共鸣点数与前置 Buff 合并点数不一致，拒绝融合以防止共鸣点数丢失。",
                    cost: effectiveCost,
                    inheritedSeriesPoints: mergedPoints);
            }

            // 4. 商店付费融合时校验玩家星尘充足；休整区免费融合跳过星尘校验
            if (!isFree && currency < effectiveCost)
            {
                return new ShopBuffFusionRecipeEvaluation(
                    recipe: recipe,
                    canFuse: false,
                    failureKind: ShopBuffFusionFailureKind.InsufficientCurrency,
                    reason: $"星尘不足（融合【{recipeLabel}】需要 {effectiveCost} 星尘，当前 {currency} 星尘）。",
                    cost: effectiveCost,
                    inheritedSeriesPoints: mergedPoints);
            }

            matchedIndices = indices;
            matchedSources = sources;

            return new ShopBuffFusionRecipeEvaluation(
                recipe: recipe,
                canFuse: true,
                failureKind: ShopBuffFusionFailureKind.None,
                reason: string.Empty,
                cost: effectiveCost,
                inheritedSeriesPoints: mergedPoints);
        }

        private ShopBuffFusionResult CreateFailureResult(
            ShopBuffFusionFailureKind failureKind,
            string message,
            BuffDefinition recipe,
            int requiredCost,
            int currency,
            IReadOnlyList<string> missingSourceBuffIds = null,
            IReadOnlyList<BuffSeriesPoint> inheritedSeriesPoints = null,
            bool isFreeFusion = false)
        {
            return new ShopBuffFusionResult(
                success: false,
                failureKind: failureKind,
                message: message,
                targetRecipe: recipe,
                consumedSourceBuffs: Array.Empty<BuffDefinition>(),
                inheritedSeriesPoints: inheritedSeriesPoints ?? Array.Empty<BuffSeriesPoint>(),
                missingSourceBuffIds: missingSourceBuffIds ?? Array.Empty<string>(),
                requiredCost: isFreeFusion ? 0 : requiredCost,
                currencySpent: 0,
                remainingCurrency: currency,
                completedFusionsCount: _completedFusionsCount,
                nextFusionCost: CurrentFusionCost,
                isFreeFusion: isFreeFusion);
        }

        private static BuffDefinition FindBuffById(IEnumerable<BuffDefinition> allBuffs, string buffId)
        {
            foreach (BuffDefinition buff in allBuffs)
            {
                if (buff != null && StringComparer.Ordinal.Equals(buff.BuffId, buffId))
                {
                    return buff;
                }
            }

            return null;
        }

        private static int FindFirstActiveBuffIndex(IList<BuffDefinition> activeBuffs, string buffId)
        {
            for (int i = 0; i < activeBuffs.Count; i++)
            {
                BuffDefinition buff = activeBuffs[i];
                if (buff != null && StringComparer.Ordinal.Equals(buff.BuffId, buffId))
                {
                    return i;
                }
            }

            return -1;
        }

        private static IReadOnlyList<BuffSeriesPoint> MergeAllSourceSeriesPoints(IReadOnlyList<BuffDefinition> sources)
        {
            if (sources == null || sources.Count == 0)
            {
                return Array.Empty<BuffSeriesPoint>();
            }

            if (sources.Count == 1)
            {
                return BuffResonanceCalculator.MergeSeriesPoints(sources[0], null);
            }

            IReadOnlyList<BuffSeriesPoint> merged = BuffResonanceCalculator.MergeSeriesPoints(sources[0], sources[1]);
            for (int i = 2; i < sources.Count; i++)
            {
                merged = BuffResonanceCalculator.MergeSeriesPoints(merged, sources[i]?.SeriesPoints);
            }

            return merged;
        }

        private static bool AreSeriesPointsEquivalent(
            IReadOnlyList<BuffSeriesPoint> expected,
            IReadOnlyList<BuffSeriesPoint> actual)
        {
            IReadOnlyDictionary<BuffSeries, int> expectedTotals = BuffResonanceCalculator.CalculateSeriesPoints(expected);
            IReadOnlyDictionary<BuffSeries, int> actualTotals = BuffResonanceCalculator.CalculateSeriesPoints(actual);

            IReadOnlyList<BuffSeries> allSeries = BuffSeriesHelper.AllValidSeries;
            for (int i = 0; i < allSeries.Count; i++)
            {
                BuffSeries series = allSeries[i];
                if (BuffResonanceCalculator.GetSeriesPoint(expectedTotals, series)
                    != BuffResonanceCalculator.GetSeriesPoint(actualTotals, series))
                {
                    return false;
                }
            }

            return BuffResonanceCalculator.GetTotalPoints(expected) == BuffResonanceCalculator.GetTotalPoints(actual);
        }

        private static string FormatBuffLabel(BuffDefinition buff)
        {
            if (buff == null)
            {
                return string.Empty;
            }

            return string.IsNullOrWhiteSpace(buff.DisplayName) ? buff.BuffId : buff.DisplayName;
        }
    }
}
