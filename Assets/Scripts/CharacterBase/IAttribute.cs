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

        /// <summary>将 CurrentHp 钳制到 [0, MaxHp]，并同步存活/阵亡状态。</summary>
        void ClampHp();
    }
}