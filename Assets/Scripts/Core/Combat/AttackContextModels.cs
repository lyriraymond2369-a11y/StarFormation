using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 标准攻击技能类型枚举（供 <see cref="AttackRequest"/> 标识出手来源性质）。
    /// </summary>
    public enum AttackSkillKind
    {
        BasicAttack = 0,
        Ultimate = 1,
        Assist = 2,
        Splash = 3,
        FollowUp = 4,
        Reaction = 5
    }

    /// <summary>
    /// 标准攻击请求只读对象（纯 C#，零 UnityEngine 依赖）：
    /// 封装单次攻击结算所需的攻击者、实际承伤目标、原始主目标、技能类型、元素类型、倍率、
    /// 行为分类标记（普攻/大招/连携/溅射）与来源标签，作为 BattlePipeline 内部攻击执行路径的标准输入。
    /// </summary>
    public sealed class AttackRequest
    {
        public ICharacterBase Attacker { get; }
        public ICharacterBase Target { get; }
        public ICharacterBase PrimaryTarget { get; }
        public AttackSkillKind SkillKind { get; }
        public ElementType Element { get; }
        public double SkillMultiplier { get; }
        public bool IsBasicAttack { get; }
        public bool IsUltimate { get; }
        public bool IsAssist { get; }
        public bool IsSplash { get; }
        public bool IsFocusRedirected { get; }
        public bool GrantActorAttackPoints { get; }
        public int TurnSequenceInRound { get; }
        public string SourceLabel { get; }
        public IReadOnlyList<string> SourceTags { get; }

        public AttackRequest(
            ICharacterBase attacker,
            ICharacterBase target,
            ICharacterBase primaryTarget = null,
            AttackSkillKind skillKind = AttackSkillKind.BasicAttack,
            ElementType element = ElementType.None,
            double skillMultiplier = 1.0,
            bool? isBasicAttack = null,
            bool? isUltimate = null,
            bool? isAssist = null,
            bool? isSplash = null,
            string sourceLabel = "",
            IReadOnlyList<string> sourceTags = null,
            bool isFocusRedirected = false,
            bool grantActorAttackPoints = false,
            int turnSequenceInRound = 0)
        {
            if (!Enum.IsDefined(typeof(AttackSkillKind), skillKind))
            {
                throw new ArgumentOutOfRangeException(nameof(skillKind), skillKind, "Invalid AttackSkillKind.");
            }

            ElementTypeUtility.Validate(element, nameof(element));

            if (double.IsNaN(skillMultiplier) || double.IsInfinity(skillMultiplier) || skillMultiplier < 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(skillMultiplier),
                    skillMultiplier,
                    "SkillMultiplier must be a non-negative finite number.");
            }

            Attacker = attacker;
            Target = target;
            PrimaryTarget = primaryTarget ?? target;
            SkillKind = skillKind;
            Element = element;
            SkillMultiplier = skillMultiplier;

            bool resolvedUltimate = isUltimate ?? (skillKind == AttackSkillKind.Ultimate);
            bool resolvedAssist = isAssist ?? (skillKind == AttackSkillKind.Assist);
            bool resolvedSplash = isSplash ?? (skillKind == AttackSkillKind.Splash);
            bool resolvedBasic = isBasicAttack ?? (!resolvedUltimate && !resolvedAssist && !resolvedSplash && skillKind == AttackSkillKind.BasicAttack);

            IsUltimate = resolvedUltimate;
            IsAssist = resolvedAssist;
            IsSplash = resolvedSplash;
            IsBasicAttack = resolvedBasic;

            IsFocusRedirected = isFocusRedirected;
            GrantActorAttackPoints = grantActorAttackPoints;
            TurnSequenceInRound = Math.Max(0, turnSequenceInRound);
            SourceLabel = sourceLabel ?? string.Empty;
            SourceTags = CopyTags(sourceTags);
        }

        private static IReadOnlyList<string> CopyTags(IReadOnlyList<string> source)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<string>();
            }

            var copy = new List<string>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(source[i]))
                {
                    copy.Add(source[i]);
                }
            }

            return copy.Count == 0 ? (IReadOnlyList<string>)Array.Empty<string>() : new ReadOnlyCollection<string>(copy);
        }
    }

    /// <summary>
    /// 标准攻击结算结果只读对象（纯 C#，零 UnityEngine 依赖）：
    /// 承载原始/最终伤害、暴击/格挡/破击判定、护盾吸收、实际扣血、触发元素反应、
    /// 目标阵亡状态以及本次攻击附加/解除的状态标记。
    /// </summary>
    public sealed class AttackOutcome
    {
        public static AttackOutcome Empty { get; } = new AttackOutcome();

        public AttackRequest Request { get; }
        public int RawDamage { get; }
        public int FinalDamage { get; }
        public bool IsCrit { get; }
        public bool IsBlocked { get; }
        public bool IsPierced { get; }
        public int ShieldAbsorbed { get; }
        public int ActualHpDamage { get; }
        public int TargetRemainingHp { get; }
        public int TargetRemainingShield { get; }
        public ElementType AttackElement { get; }
        public ElementReactionType TriggeredReaction { get; }
        public bool TargetDefeated { get; }
        public IReadOnlyList<string> AppliedStatusTags { get; }
        public IReadOnlyList<string> ClearedStatusTags { get; }
        public IReadOnlyList<string> TriggerTags { get; }

        public AttackOutcome(
            AttackRequest request = null,
            int rawDamage = 0,
            int finalDamage = 0,
            bool isCrit = false,
            bool isBlocked = false,
            bool isPierced = false,
            int shieldAbsorbed = 0,
            int actualHpDamage = 0,
            int targetRemainingHp = 0,
            int targetRemainingShield = 0,
            ElementType attackElement = ElementType.None,
            ElementReactionType triggeredReaction = ElementReactionType.None,
            bool targetDefeated = false,
            IReadOnlyList<string> appliedStatusTags = null,
            IReadOnlyList<string> clearedStatusTags = null,
            IReadOnlyList<string> triggerTags = null)
        {
            ElementTypeUtility.Validate(attackElement, nameof(attackElement));
            ElementReactionTypeUtility.Validate(triggeredReaction, nameof(triggeredReaction));

            Request = request;
            RawDamage = Math.Max(0, rawDamage);
            FinalDamage = Math.Max(0, finalDamage);
            IsCrit = isCrit;
            IsBlocked = isBlocked;
            IsPierced = isPierced;
            ShieldAbsorbed = Math.Max(0, shieldAbsorbed);
            ActualHpDamage = Math.Max(0, actualHpDamage);
            TargetRemainingHp = Math.Max(0, targetRemainingHp);
            TargetRemainingShield = Math.Max(0, targetRemainingShield);
            AttackElement = attackElement;
            TriggeredReaction = triggeredReaction;
            TargetDefeated = targetDefeated;
            AppliedStatusTags = CopyTags(appliedStatusTags);
            ClearedStatusTags = CopyTags(clearedStatusTags);
            TriggerTags = CopyTags(triggerTags);
        }

        private static IReadOnlyList<string> CopyTags(IReadOnlyList<string> source)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<string>();
            }

            var copy = new List<string>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(source[i]))
                {
                    copy.Add(source[i]);
                }
            }

            return copy.Count == 0 ? (IReadOnlyList<string>)Array.Empty<string>() : new ReadOnlyCollection<string>(copy);
        }
    }
}
