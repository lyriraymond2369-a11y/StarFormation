using System;

namespace StarGrid.Core
{
    /// <summary>
    /// 基于 System.Random 的固定种子纯 C# 随机源实现。
    /// </summary>
    public sealed class SeededRandomSource : IRandomSource
    {
        private readonly Random _random;

        public SeededRandomSource(int seed)
        {
            _random = new Random(seed);
        }

        public int NextInclusive(int min, int max)
        {
            if (min > max)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(min),
                    min,
                    $"min ({min}) must be less than or equal to max ({max}).");
            }

            if (min == max)
            {
                return min;
            }

            long range = (long)max - min + 1L;
            if (range <= int.MaxValue)
            {
                return min + _random.Next((int)range);
            }

            return (int)(min + (long)(_random.NextDouble() * range));
        }
    }
}
