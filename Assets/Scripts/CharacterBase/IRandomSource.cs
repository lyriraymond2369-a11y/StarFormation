namespace StarGrid.Core
{
    /// <summary>
    /// 可注入的纯 C# 随机源契约，用于属性浮动等需要可复现随机性的逻辑。
    /// </summary>
    public interface IRandomSource
    {
        /// <summary>
        /// 返回 [min, max] 闭区间内的随机整数。
        /// </summary>
        int NextInclusive(int min, int max);
    }
}
