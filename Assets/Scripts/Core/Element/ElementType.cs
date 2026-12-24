using System;

namespace StarGrid.Core
{
    /// <summary>
    /// 原神式七元素属性枚举（零 UnityEngine 依赖）：
    /// 供角色定义、单位附着状态、【元素附着】词条解析与战斗管线透传共用。
    /// 仅水/火/雷/草可直接附着到单位身上；风/岩/冰仅用于攻击携带以触发元素反应。
    /// </summary>
    public enum ElementType
    {
        None = 0,
        Hydro = 1,   // 水
        Pyro = 2,    // 火
        Anemo = 3,   // 风
        Electro = 4, // 雷
        Cryo = 5,    // 冰
        Dendro = 6,  // 草
        Geo = 7      // 岩
    }

    /// <summary>
    /// 元素枚举校验与中文名互转工具（零 UnityEngine 依赖）。
    /// </summary>
    public static class ElementTypeUtility
    {
        /// <summary>判断元素枚举值是否合法（None=0 .. Geo=7）。</summary>
        public static bool IsDefined(ElementType element)
        {
            return element >= ElementType.None && element <= ElementType.Geo;
        }

        /// <summary>判断元素是否为有效七元素之一（排除 None 与非法值；用于词条解析与攻击携带元素）。</summary>
        public static bool IsAttachable(ElementType element)
        {
            return element >= ElementType.Hydro && element <= ElementType.Geo;
        }

        /// <summary>
        /// 判断元素是否允许直接附着到单位身上（T21.1：仅水/火/雷/草返回 true；风/岩/冰与 None 返回 false）。
        /// </summary>
        public static bool IsDirectlyAttachable(this ElementType element)
        {
            return element == ElementType.Hydro
                || element == ElementType.Pyro
                || element == ElementType.Electro
                || element == ElementType.Dendro;
        }

        /// <summary>校验元素枚举值是否合法，非法时抛出 ArgumentOutOfRangeException。</summary>
        public static void Validate(ElementType element, string paramName)
        {
            if (!IsDefined(element))
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    element,
                    "ElementType must be within [None(0), Geo(7)].");
            }
        }

        /// <summary>返回元素中文显示名（水/火/风/雷/冰/草/岩/无）。</summary>
        public static string FormatDisplayName(ElementType element)
        {
            switch (element)
            {
                case ElementType.Hydro:
                    return "水";
                case ElementType.Pyro:
                    return "火";
                case ElementType.Anemo:
                    return "风";
                case ElementType.Electro:
                    return "雷";
                case ElementType.Cryo:
                    return "冰";
                case ElementType.Dendro:
                    return "草";
                case ElementType.Geo:
                    return "岩";
                default:
                    return "无";
            }
        }

        /// <summary>
        /// 尝试将中文元素名（水/火/风/雷/冰/草/岩）解析为对应的 <see cref="ElementType"/>。
        /// 仅匹配 7 种可附着元素；空白、未知字符或 "无" 返回 false 并输出 ElementType.None。
        /// </summary>
        public static bool TryParseChinese(string text, out ElementType element)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                element = ElementType.None;
                return false;
            }

            switch (text.Trim())
            {
                case "水":
                    element = ElementType.Hydro;
                    return true;
                case "火":
                    element = ElementType.Pyro;
                    return true;
                case "风":
                    element = ElementType.Anemo;
                    return true;
                case "雷":
                    element = ElementType.Electro;
                    return true;
                case "冰":
                    element = ElementType.Cryo;
                    return true;
                case "草":
                    element = ElementType.Dendro;
                    return true;
                case "岩":
                    element = ElementType.Geo;
                    return true;
                default:
                    element = ElementType.None;
                    return false;
            }
        }
    }
}
