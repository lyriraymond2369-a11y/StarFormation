namespace StarGrid.Core
{
    public interface IAttribute
    {
        int MaxHp { get; }
        int CurrentHp { get; }
        int Attack { get; }
        int Defense { get; }
        int Speed { get; }
        bool IsAlive { get; }

        /// <summary>受控扣血，返回实际扣除的 HP。</summary>
        int TakeDamage(int amount);

        /// <summary>受控治疗，返回实际恢复的 HP。</summary>
        int Heal(int amount);

        /// <summary>
        /// 复活已阵亡单位，将 CurrentHp 钳制到 [1, MaxHp] 并恢复存活态；
        /// 若单位当前已存活则不产生任何副作用并返回 0。
        /// </summary>
        int Revive(int hp);

        /// <summary>将 CurrentHp 钳制到 [0, MaxHp]，并同步存活/阵亡状态。</summary>
        void ClampHp();
    }
}