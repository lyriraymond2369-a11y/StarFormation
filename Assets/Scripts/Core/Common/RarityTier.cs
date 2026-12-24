using System;

namespace StarGrid.Core
{
    /// <summary>
    /// 统一星级分级枚举（角色档案、单位模板、永久 Buff 与遗物共用，零 UnityEngine 依赖）。
    /// </summary>
    public enum RarityTier
    {
        OneStar = 1,
        TwoStar = 2,
        ThreeStar = 3
    }

    /// <summary>
    /// 星级校验与中文可读文本格式化工具（严禁使用未收录 Unicode 符号）。
    /// </summary>
    public static class RarityTierUtility
    {
        /// <summary>校验星级枚举是否落在合法范围（OneStar=1 .. ThreeStar=3）。</summary>
        public static bool IsDefined(RarityTier rarity)
        {
            return rarity == RarityTier.OneStar
                || rarity == RarityTier.TwoStar
                || rarity == RarityTier.ThreeStar;
        }

        /// <summary>校验星级枚举合法性，非法时抛出 ArgumentOutOfRangeException。</summary>
        public static void Validate(RarityTier rarity, string paramName)
        {
            if (!IsDefined(rarity))
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    rarity,
                    "RarityTier must be OneStar (1), TwoStar (2), or ThreeStar (3).");
            }
        }

        /// <summary>格式化纯文本星级标签（如 "1星" / "2星" / "3星"）。</summary>
        public static string FormatLabel(RarityTier rarity)
        {
            switch (rarity)
            {
                case RarityTier.OneStar:
                    return "1星";
                case RarityTier.TwoStar:
                    return "2星";
                case RarityTier.ThreeStar:
                    return "3星";
                default:
                    return $"{(int)rarity}星";
            }
        }

        /// <summary>格式化方括号星级标签（如 "[1星]" / "[2星]" / "[3星]"）。</summary>
        public static string FormatBracketTag(RarityTier rarity)
        {
            return $"[{FormatLabel(rarity)}]";
        }

        /// <summary>获取星级对应的富文本十六进制色码（暗色科技风高对比度）。</summary>
        public static string GetRichTextColorHex(RarityTier rarity)
        {
            switch (rarity)
            {
                case RarityTier.ThreeStar:
                    return "#FBBF24";
                case RarityTier.TwoStar:
                    return "#38BDF8";
                default:
                    return "#CBD5E1";
            }
        }

        /// <summary>格式化带色标的富文本星级标签（如 &lt;color=#FBBF24&gt;3星&lt;/color&gt;）。</summary>
        public static string FormatRichTextLabel(RarityTier rarity)
        {
            return $"<color={GetRichTextColorHex(rarity)}>{FormatLabel(rarity)}</color>";
        }
    }
}
