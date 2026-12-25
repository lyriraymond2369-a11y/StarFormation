using System;

namespace StarGrid.Core
{
    /// <summary>
    /// 【集中】伤害转移范围模式（同阵营同时最多 1 名单位持有）。
    /// 九宫格列主序：前排 1/2/3、中排 4/5/6、后排 7/8/9；
    /// 横向（同行）= {1,4,7} / {2,5,8} / {3,6,9}（Row 相同）；
    /// 纵向（同列/同排位线）= {1,2,3} / {4,5,6} / {7,8,9}（Col 相同）。
    /// </summary>
    public enum FocusMode
    {
        None = 0,
        All = 1,
        Horizontal = 2,
        Vertical = 3
    }

    /// <summary>
    /// 【集中】模式校验、中文参数解析与显示名格式化工具（纯 C#，零 UnityEngine 依赖）。
    /// </summary>
    public static class FocusModeUtility
    {
        /// <summary>校验 FocusMode 枚举值合法性。</summary>
        public static void Validate(FocusMode mode, string paramName)
        {
            if (!Enum.IsDefined(typeof(FocusMode), mode))
            {
                throw new ArgumentOutOfRangeException(paramName, mode, "Invalid FocusMode.");
            }
        }

        /// <summary>尝试将中文模式后缀（全体 / 横向 / 纵向）解析为 FocusMode。</summary>
        public static bool TryParseChinese(string text, out FocusMode mode)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                mode = FocusMode.None;
                return false;
            }

            switch (text.Trim())
            {
                case "全体":
                    mode = FocusMode.All;
                    return true;
                case "横向":
                    mode = FocusMode.Horizontal;
                    return true;
                case "纵向":
                    mode = FocusMode.Vertical;
                    return true;
                default:
                    mode = FocusMode.None;
                    return false;
            }
        }

        /// <summary>格式化 FocusMode 对应的中文显示标签。</summary>
        public static string FormatDisplayName(FocusMode mode)
        {
            switch (mode)
            {
                case FocusMode.All:
                    return "全体";
                case FocusMode.Horizontal:
                    return "横向";
                case FocusMode.Vertical:
                    return "纵向";
                default:
                    return "无";
            }
        }
    }
}
