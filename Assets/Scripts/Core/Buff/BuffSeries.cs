using System;
using System.Collections.Generic;

namespace StarGrid.Core.Buff
{
    /// <summary>
    /// 系列 Buff 流派枚举（纯 C#，零 UnityEngine 依赖）。
    /// 展示解耦约定：枚举本身不绑定中文名、色值或图标路径，JSON 中严格按枚举名字符串序列化/解析，禁用数字下标。
    /// </summary>
    public enum BuffSeries
    {
        /// <summary>默认兜底值（配置加载时应拦截，严禁写入正式配置）。</summary>
        None = 0,

        /// <summary>坍缩系列。</summary>
        Collapse = 1,

        /// <summary>蚀变系列。</summary>
        Corrosion = 2,

        /// <summary>霜镜系列。</summary>
        FrostMirror = 3,

        /// <summary>壁垒系列。</summary>
        Bastion = 4,

        /// <summary>变轨系列。</summary>
        OrbitShift = 5,

        /// <summary>谐振系列。</summary>
        Resonance = 6,

        /// <summary>连星系列。</summary>
        TwinStar = 7,

        /// <summary>星雨系列。</summary>
        Starfall = 8,

        /// <summary>虚无系列。</summary>
        Void = 9
    }

    /// <summary>
    /// <see cref="BuffSeries"/> 严格字符串解析与校验辅助类（拒绝数字下标与 None）。
    /// </summary>
    public static class BuffSeriesHelper
    {
        private static readonly IReadOnlyList<BuffSeries> ValidSeriesList = Array.AsReadOnly(new[]
        {
            BuffSeries.Collapse,
            BuffSeries.Corrosion,
            BuffSeries.FrostMirror,
            BuffSeries.Bastion,
            BuffSeries.OrbitShift,
            BuffSeries.Resonance,
            BuffSeries.TwinStar,
            BuffSeries.Starfall,
            BuffSeries.Void
        });

        /// <summary>全部合法系列列表（不含 <see cref="BuffSeries.None"/>，按枚举顺序）。</summary>
        public static IReadOnlyList<BuffSeries> AllValidSeries => ValidSeriesList;

        /// <summary>判断系列枚举是否为合法非 None 值。</summary>
        public static bool IsValidSeries(BuffSeries series)
        {
            return series != BuffSeries.None && Enum.IsDefined(typeof(BuffSeries), series);
        }

        /// <summary>
        /// 按枚举名严格解析 <see cref="BuffSeries"/>：
        /// 1. 拒绝空字符串与纯数字字符串（禁用数字下标）；
        /// 2. 大小写不敏感匹配标准枚举名；
        /// 3. 拒绝 <see cref="BuffSeries.None"/> 与未知名称。
        /// </summary>
        public static bool TryParseStrict(string raw, out BuffSeries series)
        {
            series = BuffSeries.None;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            string trimmed = raw.Trim();
            if (IsNumericToken(trimmed))
            {
                return false;
            }

            if (Enum.TryParse(trimmed, ignoreCase: true, out BuffSeries parsed) && IsValidSeries(parsed))
            {
                series = parsed;
                return true;
            }

            return false;
        }

        /// <summary>将合法 <see cref="BuffSeries"/> 序列化为规范 JSON 枚举名字符串。</summary>
        public static string ToJsonString(BuffSeries series)
        {
            if (!IsValidSeries(series))
            {
                throw new ArgumentOutOfRangeException(nameof(series), series, "BuffSeries must be a valid non-None series.");
            }

            return series.ToString();
        }

        internal static bool IsNumericToken(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            int start = (value[0] == '+' || value[0] == '-') ? 1 : 0;
            if (start >= value.Length)
            {
                return false;
            }

            for (int i = start; i < value.Length; i++)
            {
                if (value[i] < '0' || value[i] > '9')
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>
    /// 单个 Buff 提供的单系共鸣点数条目（不可变值类型，支持单系 +2 或双系各 +1 组合）。
    /// </summary>
    public readonly struct BuffSeriesPoint : IEquatable<BuffSeriesPoint>
    {
        public BuffSeries Series { get; }
        public int Points { get; }

        public BuffSeriesPoint(BuffSeries series, int points)
        {
            if (!BuffSeriesHelper.IsValidSeries(series))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(series),
                    series,
                    "BuffSeriesPoint requires a valid non-None BuffSeries.");
            }

            if (points <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(points),
                    points,
                    "BuffSeriesPoint points must be > 0.");
            }

            Series = series;
            Points = points;
        }

        public bool Equals(BuffSeriesPoint other)
        {
            return Series == other.Series && Points == other.Points;
        }

        public override bool Equals(object obj)
        {
            return obj is BuffSeriesPoint other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return ((int)Series * 397) ^ Points;
            }
        }

        public static bool operator ==(BuffSeriesPoint left, BuffSeriesPoint right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(BuffSeriesPoint left, BuffSeriesPoint right)
        {
            return !left.Equals(right);
        }

        public override string ToString()
        {
            return $"{Series}+{Points}";
        }
    }

    /// <summary>
    /// 系列 Buff 阶位枚举（纯 C#，零引擎依赖；不绑定中文显示名/色值）。
    /// </summary>
    public enum BuffTier
    {
        /// <summary>未指定（仅用于旧版 schema v1 Buff 兼容兜底；v2 配置加载时拦截）。</summary>
        None = 0,

        /// <summary>常规 1★ 系列 Buff。</summary>
        Star1 = 1,

        /// <summary>常规 2★ 系列 Buff。</summary>
        Star2 = 2,

        /// <summary>事件独立 3★ 系列 Buff（默认要求总系列点数 == 2）。</summary>
        Star3Event = 3,

        /// <summary>商店融合产出 EX Buff（不进入常规随机池）。</summary>
        FusionEx = 4
    }

    /// <summary>
    /// <see cref="BuffTier"/> 严格字符串解析与校验辅助类。
    /// </summary>
    public static class BuffTierHelper
    {
        public static bool IsValidSeriesTier(BuffTier tier)
        {
            return tier != BuffTier.None && Enum.IsDefined(typeof(BuffTier), tier);
        }

        public static bool TryParseStrict(string raw, out BuffTier tier)
        {
            tier = BuffTier.None;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            string trimmed = raw.Trim();
            if (BuffSeriesHelper.IsNumericToken(trimmed))
            {
                return false;
            }

            if (Enum.TryParse(trimmed, ignoreCase: true, out BuffTier parsed) && IsValidSeriesTier(parsed))
            {
                tier = parsed;
                return true;
            }

            return false;
        }

        public static string ToJsonString(BuffTier tier)
        {
            if (!IsValidSeriesTier(tier))
            {
                throw new ArgumentOutOfRangeException(nameof(tier), tier, "BuffTier must be a valid non-None tier.");
            }

            return tier.ToString();
        }
    }

    /// <summary>
    /// 系列 Buff 来源渠道枚举（纯 C#，零引擎依赖；用于池隔离与校验约束）。
    /// </summary>
    public enum BuffSourceChannel
    {
        /// <summary>未指定（仅用于旧版 schema v1 Buff 兼容兜底；v2 配置加载时拦截）。</summary>
        None = 0,

        /// <summary>常规随机奖励/商店池（通常为 1★ / 2★）。</summary>
        StandardPool = 1,

        /// <summary>事件专属产出（如事件独立 3★，不进入常规随机池）。</summary>
        Event = 2,

        /// <summary>商店融合产出（融合 EX，不进入常规随机池）。</summary>
        ShopFusion = 3
    }

    /// <summary>
    /// <see cref="BuffSourceChannel"/> 严格字符串解析与校验辅助类。
    /// </summary>
    public static class BuffSourceChannelHelper
    {
        public static bool IsValidChannel(BuffSourceChannel channel)
        {
            return channel != BuffSourceChannel.None && Enum.IsDefined(typeof(BuffSourceChannel), channel);
        }

        public static bool TryParseStrict(string raw, out BuffSourceChannel channel)
        {
            channel = BuffSourceChannel.None;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return false;
            }

            string trimmed = raw.Trim();
            if (BuffSeriesHelper.IsNumericToken(trimmed))
            {
                return false;
            }

            if (Enum.TryParse(trimmed, ignoreCase: true, out BuffSourceChannel parsed) && IsValidChannel(parsed))
            {
                channel = parsed;
                return true;
            }

            return false;
        }

        public static string ToJsonString(BuffSourceChannel channel)
        {
            if (!IsValidChannel(channel))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(channel),
                    channel,
                    "BuffSourceChannel must be a valid non-None channel.");
            }

            return channel.ToString();
        }
    }
}
