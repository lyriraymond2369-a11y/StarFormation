using System;

namespace StarGrid.Core
{
    /// <summary>
    /// T21 / T21.1 / T44 元素反应类型枚举（零 UnityEngine 依赖）：
    /// 覆盖蒸发、融化、超导、超载、感电、绽放（水/雷）、扩散、结晶、冻结与燃烧（共 11 个非 None 枚举值）。
    /// </summary>
    public enum ElementReactionType
    {
        None = 0,
        Vaporize = 1,       // 蒸发（水+火 / 火+水，可逆向）
        Melt = 2,           // 融化（火+冰，不可逆向）
        Superconduct = 3,   // 超导（冰+雷 / 雷+冰，可逆向）
        Overload = 4,       // 超载（火+雷 / 雷+火，可逆向）
        ElectroCharged = 5, // 感电（水+雷 / 雷+水，可逆向）
        BloomHydro = 6,     // 绽放（水）（草+水 / 水+草，可逆向）
        BloomElectro = 7,   // 绽放（雷）（草+雷 / 雷+草，可逆向）
        Swirl = 8,          // 扩散（风+水/火/雷/冰，不可逆向）
        Crystallize = 9,    // 结晶（岩+水/火/雷/冰，不可逆向）
        Freeze = 10,        // 冻结（冰+水，不可逆向）
        Burning = 11        // 燃烧（火+草 / 草+火，可逆向）
    }

    /// <summary>
    /// 元素反应枚举校验与中文显示名工具（零 UnityEngine 依赖）。
    /// </summary>
    public static class ElementReactionTypeUtility
    {
        /// <summary>判断元素反应枚举值是否合法（None=0 .. Burning=11）。</summary>
        public static bool IsDefined(ElementReactionType reaction)
        {
            return reaction >= ElementReactionType.None && reaction <= ElementReactionType.Burning;
        }

        /// <summary>校验元素反应枚举值是否合法，非法时抛出 ArgumentOutOfRangeException。</summary>
        public static void Validate(ElementReactionType reaction, string paramName)
        {
            if (!IsDefined(reaction))
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    reaction,
                    "ElementReactionType must be within [None(0), Burning(11)].");
            }
        }

        /// <summary>返回元素反应中文显示名（用于战报、日志与飘字）。</summary>
        public static string FormatDisplayName(ElementReactionType reaction)
        {
            switch (reaction)
            {
                case ElementReactionType.Vaporize:
                    return "蒸发";
                case ElementReactionType.Melt:
                    return "融化";
                case ElementReactionType.Superconduct:
                    return "超导";
                case ElementReactionType.Overload:
                    return "超载";
                case ElementReactionType.ElectroCharged:
                    return "感电";
                case ElementReactionType.BloomHydro:
                    return "绽放（水）";
                case ElementReactionType.BloomElectro:
                    return "绽放（雷）";
                case ElementReactionType.Swirl:
                    return "扩散";
                case ElementReactionType.Crystallize:
                    return "结晶";
                case ElementReactionType.Freeze:
                    return "冻结";
                case ElementReactionType.Burning:
                    return "燃烧";
                default:
                    return "无";
            }
        }
    }

    /// <summary>
    /// 绽放反应施加的【寄生-X】持续状态只读快照（不可变值类型，零 UnityEngine 依赖）。
    /// </summary>
    public readonly struct ParasiteEffect
    {
        public static readonly ParasiteEffect None = default;

        private readonly int _damagePerTurn;
        private readonly int _remainingTurns;
        private readonly string _sourceUnitId;
        private readonly ElementReactionType _sourceReactionType;

        /// <summary>每个己方小回合开始时触发的寄生固定伤害值 X（水绽放 20 / 雷绽放 30）。</summary>
        public int DamagePerTurn => _damagePerTurn;

        /// <summary>剩余己方小回合数（水绽放初始 3 / 雷绽放初始 2）。</summary>
        public int RemainingTurns => _remainingTurns;

        /// <summary>施加该寄生状态的攻击者 InstanceId（用于同步回血）。</summary>
        public string SourceUnitId => _sourceUnitId ?? string.Empty;

        /// <summary>触发该寄生状态的绽放反应类型（BloomHydro / BloomElectro）。</summary>
        public ElementReactionType SourceReactionType => _sourceReactionType;

        /// <summary>当前寄生状态是否处于生效期。</summary>
        public bool IsActive => _damagePerTurn > 0 && _remainingTurns > 0;

        public ParasiteEffect(
            int damagePerTurn,
            int remainingTurns,
            string sourceUnitId,
            ElementReactionType sourceReactionType = ElementReactionType.BloomHydro)
        {
            if (damagePerTurn < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(damagePerTurn),
                    damagePerTurn,
                    "Parasite DamagePerTurn must be non-negative.");
            }

            if (remainingTurns < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(remainingTurns),
                    remainingTurns,
                    "Parasite RemainingTurns must be non-negative.");
            }

            ElementReactionTypeUtility.Validate(sourceReactionType, nameof(sourceReactionType));

            _damagePerTurn = damagePerTurn;
            _remainingTurns = remainingTurns;
            _sourceUnitId = string.IsNullOrWhiteSpace(sourceUnitId) ? string.Empty : sourceUnitId.Trim();
            _sourceReactionType = sourceReactionType;
        }
    }

    /// <summary>
    /// 角色所属方单个己方小回合开始推进（TickOwnerSmallTurnStart）的只读结算结果。
    /// </summary>
    public readonly struct OwnerSmallTurnTickResult
    {
        private readonly bool _elementCleared;
        private readonly ElementType _clearedElement;
        private readonly bool _superconductExpired;
        private readonly bool _parasiteTriggered;
        private readonly int _parasiteDamage;
        private readonly string _parasiteSourceUnitId;
        private readonly ElementReactionType _parasiteReactionType;
        private readonly int _parasiteRemainingTurnsAfterTick;

        /// <summary>本小回合倒计时归零后是否自动清除了附着元素（【元素摆脱】）。</summary>
        public bool ElementCleared => _elementCleared;

        /// <summary>被【元素摆脱】清除的原附着元素（未清除时为 None）。</summary>
        public ElementType ClearedElement => _clearedElement;

        /// <summary>超导【受伤提升-50】是否在本小回合倒计时归零到期。</summary>
        public bool SuperconductExpired => _superconductExpired;

        /// <summary>本小回合开始时是否触发了【寄生-X】跳伤。</summary>
        public bool ParasiteTriggered => _parasiteTriggered;

        /// <summary>本次触发的寄生固定伤害值 X（未触发时为 0）。</summary>
        public int ParasiteDamage => _parasiteDamage;

        /// <summary>本次寄生跳伤对应的施加者 InstanceId（用于回血）。</summary>
        public string ParasiteSourceUnitId => _parasiteSourceUnitId ?? string.Empty;

        /// <summary>本次寄生来源的绽放反应类型。</summary>
        public ElementReactionType ParasiteReactionType => _parasiteReactionType;

        /// <summary>本次触发后剩余的寄生小回合数。</summary>
        public int ParasiteRemainingTurnsAfterTick => _parasiteRemainingTurnsAfterTick;

        public OwnerSmallTurnTickResult(
            bool elementCleared,
            ElementType clearedElement,
            bool superconductExpired,
            bool parasiteTriggered,
            int parasiteDamage,
            string parasiteSourceUnitId,
            ElementReactionType parasiteReactionType,
            int parasiteRemainingTurnsAfterTick)
        {
            _elementCleared = elementCleared;
            _clearedElement = clearedElement;
            _superconductExpired = superconductExpired;
            _parasiteTriggered = parasiteTriggered;
            _parasiteDamage = Math.Max(0, parasiteDamage);
            _parasiteSourceUnitId = parasiteSourceUnitId ?? string.Empty;
            _parasiteReactionType = parasiteReactionType;
            _parasiteRemainingTurnsAfterTick = Math.Max(0, parasiteRemainingTurnsAfterTick);
        }
    }
}
