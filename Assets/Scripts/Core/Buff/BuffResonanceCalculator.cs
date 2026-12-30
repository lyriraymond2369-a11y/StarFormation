using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StarGrid.Core.Buff
{
    /// <summary>
    /// 系列 Buff 共鸣点数汇总与商店融合无损继承计算器（纯 C#，零 UnityEngine 依赖）。
    /// </summary>
    public static class BuffResonanceCalculator
    {
        /// <summary>
        /// 统计当前持有 Buff 列表的各 <see cref="BuffSeries"/> 总点数。
        /// 返回包含全部 8 个合法系列键的只读字典（未持有的系列为 0，不含 <see cref="BuffSeries.None"/>）。
        /// 自动忽略 null 项与无系列点数的旧版 v1 Buff。
        /// </summary>
        public static IReadOnlyDictionary<BuffSeries, int> CalculateSeriesPoints(IEnumerable<BuffDefinition> buffs)
        {
            Dictionary<BuffSeries, int> totals = CreateZeroTotals();
            if (buffs == null)
            {
                return new ReadOnlyDictionary<BuffSeries, int>(totals);
            }

            foreach (BuffDefinition buff in buffs)
            {
                if (buff == null || buff.SeriesPoints == null || buff.SeriesPoints.Count == 0)
                {
                    continue;
                }

                AccumulatePoints(totals, buff.SeriesPoints);
            }

            return new ReadOnlyDictionary<BuffSeries, int>(totals);
        }

        /// <summary>
        /// 直接统计一组 <see cref="BuffSeriesPoint"/> 的各系列总点数（返回全部 8 个合法系列键，缺省为 0）。
        /// </summary>
        public static IReadOnlyDictionary<BuffSeries, int> CalculateSeriesPoints(IEnumerable<BuffSeriesPoint> points)
        {
            Dictionary<BuffSeries, int> totals = CreateZeroTotals();
            if (points == null)
            {
                return new ReadOnlyDictionary<BuffSeries, int>(totals);
            }

            foreach (BuffSeriesPoint point in points)
            {
                ValidatePoint(point);
                totals[point.Series] = checked(totals[point.Series] + point.Points);
            }

            return new ReadOnlyDictionary<BuffSeries, int>(totals);
        }

        /// <summary>
        /// 商店融合时无损继承 A 与 B 双方系列点数：同系相加（如 1+1=2、2+1=3），异系完整保留。
        /// 返回按 <see cref="BuffSeries"/> 枚举顺序排列的只读列表（仅包含点数 > 0 的系列）。
        /// </summary>
        public static IReadOnlyList<BuffSeriesPoint> MergeSeriesPoints(
            IReadOnlyList<BuffSeriesPoint> first,
            IReadOnlyList<BuffSeriesPoint> second)
        {
            Dictionary<BuffSeries, int> totals = CreateZeroTotals();
            if (first != null && first.Count > 0)
            {
                AccumulatePoints(totals, first);
            }

            if (second != null && second.Count > 0)
            {
                AccumulatePoints(totals, second);
            }

            IReadOnlyList<BuffSeries> ordered = BuffSeriesHelper.AllValidSeries;
            var merged = new List<BuffSeriesPoint>(ordered.Count);
            for (int i = 0; i < ordered.Count; i++)
            {
                BuffSeries series = ordered[i];
                int sum = totals[series];
                if (sum > 0)
                {
                    merged.Add(new BuffSeriesPoint(series, sum));
                }
            }

            return merged.Count == 0 ? Array.Empty<BuffSeriesPoint>() : Array.AsReadOnly(merged.ToArray());
        }

        /// <summary>
        /// 商店融合便捷重载：无损合并两个 <see cref="BuffDefinition"/> 的系列点数。
        /// </summary>
        public static IReadOnlyList<BuffSeriesPoint> MergeSeriesPoints(BuffDefinition first, BuffDefinition second)
        {
            return MergeSeriesPoints(first?.SeriesPoints, second?.SeriesPoints);
        }

        /// <summary>计算单组系列点数条目的总点数之和。</summary>
        public static int GetTotalPoints(IReadOnlyList<BuffSeriesPoint> points)
        {
            if (points == null || points.Count == 0)
            {
                return 0;
            }

            int total = 0;
            for (int i = 0; i < points.Count; i++)
            {
                ValidatePoint(points[i]);
                total = checked(total + points[i].Points);
            }

            return total;
        }

        /// <summary>安全读取指定系列的点数（None 或缺键返回 0）。</summary>
        public static int GetSeriesPoint(IReadOnlyDictionary<BuffSeries, int> totals, BuffSeries series)
        {
            if (totals == null || !BuffSeriesHelper.IsValidSeries(series))
            {
                return 0;
            }

            return totals.TryGetValue(series, out int value) ? value : 0;
        }

        private static Dictionary<BuffSeries, int> CreateZeroTotals()
        {
            IReadOnlyList<BuffSeries> ordered = BuffSeriesHelper.AllValidSeries;
            var totals = new Dictionary<BuffSeries, int>(ordered.Count);
            for (int i = 0; i < ordered.Count; i++)
            {
                totals[ordered[i]] = 0;
            }

            return totals;
        }

        private static void AccumulatePoints(Dictionary<BuffSeries, int> totals, IReadOnlyList<BuffSeriesPoint> points)
        {
            for (int i = 0; i < points.Count; i++)
            {
                BuffSeriesPoint point = points[i];
                ValidatePoint(point);
                totals[point.Series] = checked(totals[point.Series] + point.Points);
            }
        }

        private static void ValidatePoint(BuffSeriesPoint point)
        {
            if (!BuffSeriesHelper.IsValidSeries(point.Series))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(point),
                    point.Series,
                    "BuffSeriesPoint contains invalid or None BuffSeries.");
            }

            if (point.Points <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(point),
                    point.Points,
                    "BuffSeriesPoint points must be > 0.");
            }
        }
    }
}
