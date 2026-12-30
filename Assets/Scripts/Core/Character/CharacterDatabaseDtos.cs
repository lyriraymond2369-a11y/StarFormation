using System;
using System.Collections.Generic;
using StarGrid.Core.Combat;

namespace StarGrid.Core.Character
{
    /// <summary>
    /// 角色数据反序列化或合法性校验失败异常（纯 C#，零 UnityEngine 依赖）。
    /// </summary>
    public sealed class CharacterDataValidationException : Exception
    {
        private readonly string _sourceName;
        private readonly string _fieldPath;

        /// <summary>出错的数据源名称（如 JSON 文件名或 UnitId）。</summary>
        public string SourceName => _sourceName;

        /// <summary>出错字段路径（如 basicAttack.multiplier）。</summary>
        public string FieldPath => _fieldPath;

        public CharacterDataValidationException(
            string message,
            string fieldPath = "$",
            string sourceName = "")
            : base(FormatMessage(message, fieldPath, sourceName))
        {
            _fieldPath = string.IsNullOrWhiteSpace(fieldPath) ? "$" : fieldPath.Trim();
            _sourceName = string.IsNullOrWhiteSpace(sourceName) ? string.Empty : sourceName.Trim();
        }

        private static string FormatMessage(string message, string fieldPath, string sourceName)
        {
            string normalizedPath = string.IsNullOrWhiteSpace(fieldPath) ? "$" : fieldPath.Trim();
            if (string.IsNullOrWhiteSpace(sourceName))
            {
                return $"[{normalizedPath}] {message}";
            }

            return $"[{sourceName.Trim()}::{normalizedPath}] {message}";
        }
    }

    /// <summary>
    /// 普攻技能 DTO（不可变只读值对象，对应 JSON 中的 basicAttack 节点）。
    /// </summary>
    public sealed class BasicAttackDto
    {
        private readonly string _name;
        private readonly string _description;
        private readonly double _multiplier;
        private readonly IReadOnlyList<CharacterEffectEntryDto> _effects;
        private readonly AttackTargetPattern? _targetPattern;
        private readonly SkillMultiplierMode _multiplierMode;

        public string Name => _name;
        public string Description => _description;
        public double Multiplier => _multiplier;
        public IReadOnlyList<CharacterEffectEntryDto> Effects => _effects;

        /// <summary>可选普攻索敌模式（null 表示沿用既有默认单体索敌）。</summary>
        public AttackTargetPattern? TargetPattern => _targetPattern;

        /// <summary>可选普攻倍率分配模式（默认 PerTarget）。</summary>
        public SkillMultiplierMode MultiplierMode => _multiplierMode;

        public BasicAttackDto(
            string name,
            string description,
            double multiplier = 1.0,
            IReadOnlyList<CharacterEffectEntryDto> effects = null,
            AttackTargetPattern? targetPattern = null,
            SkillMultiplierMode multiplierMode = SkillMultiplierMode.PerTarget)
        {
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("BasicAttackDto.Name cannot be empty or whitespace.", nameof(name));
            }

            if (description == null)
            {
                throw new ArgumentNullException(nameof(description));
            }

            if (string.IsNullOrWhiteSpace(description))
            {
                throw new ArgumentException("BasicAttackDto.Description cannot be empty or whitespace.", nameof(description));
            }

            if (double.IsNaN(multiplier) || double.IsInfinity(multiplier) || multiplier < 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(multiplier),
                    multiplier,
                    "BasicAttackDto.Multiplier must be a non-negative finite number.");
            }

            if (targetPattern.HasValue && !Enum.IsDefined(typeof(AttackTargetPattern), targetPattern.Value))
            {
                throw new ArgumentOutOfRangeException(nameof(targetPattern), targetPattern.Value, "Invalid AttackTargetPattern.");
            }

            if (!Enum.IsDefined(typeof(SkillMultiplierMode), multiplierMode))
            {
                throw new ArgumentOutOfRangeException(nameof(multiplierMode), multiplierMode, "Invalid SkillMultiplierMode.");
            }

            _name = name.Trim();
            _description = description.Trim();
            _multiplier = multiplier;
            _effects = CharacterEffectEntryDto.NormalizeList(effects, nameof(effects));
            _targetPattern = targetPattern;
            _multiplierMode = multiplierMode;
        }
    }

    /// <summary>
    /// 角色结构化战斗效果条目 DTO（Schema v2，不可变只读值对象，零 UnityEngine 依赖）。
    /// 供运行时直接按结构化字段执行大招/被动/普攻效果，避免解析中文描述文案。
    /// </summary>
    public sealed class CharacterEffectEntryDto
    {
        private const char ForbiddenTriangleSymbol = '\u25B6';

        private readonly string _trigger;
        private readonly string _condition;
        private readonly string _target;
        private readonly string _effect;
        private readonly double? _value;
        private readonly ElementType _element;
        private readonly IReadOnlyList<string> _keywords;

        /// <summary>触发时机（如 OnUltimateHit / OnUltimateResolved / OnBattleStart / OnRoundStart / OnUnitDefeated）。</summary>
        public string Trigger => _trigger;

        /// <summary>将字符串触发时机映射为统一 <see cref="CombatTriggerTiming"/> 枚举（未知值安全降级为 Custom）。</summary>
        public CombatTriggerTiming TriggerTiming => CombatTriggerTimingHelper.ParseOrCustom(_trigger, out _);

        /// <summary>可选前置条件（如 null / SelfHasShield / SelfHasNoShield / SelfInFrontColumn）。</summary>
        public string Condition => _condition;

        /// <summary>目标选择器（如 PrimaryTarget / Self / AllAliveAllies / AllAliveEnemies / DirectlyBehindAlly / DirectlyInFrontAlly / NextAlly / PreviousAlly / SameRowAllies / SameColumnAllies / NextAliveAllyDpsOrSpeedster）。</summary>
        public string Target => _target;

        /// <summary>效果类型（如 ApplyElementAttachment / ApplySpiritShield / GrantKeywords / ApplyHpBoost / ApplyBlockPower）。</summary>
        public string Effect => _effect;

        /// <summary>可选数值参数（如灵盾百分比 20、生命提升百分比 100；无数值效果时为 null）。</summary>
        public double? Value => _value;

        /// <summary>可选元素类型参数（如 ElementType.Geo；默认 ElementType.None）。</summary>
        public ElementType Element => _element;

        /// <summary>可选词条名称列表（不含方括号，如 ["点数储备", "连携"]；默认空只读列表）。</summary>
        public IReadOnlyList<string> Keywords => _keywords;

        public CharacterEffectEntryDto(
            string trigger,
            string target,
            string effect,
            string condition = null,
            double? value = null,
            ElementType element = ElementType.None,
            IReadOnlyList<string> keywords = null)
        {
            if (trigger == null)
            {
                throw new ArgumentNullException(nameof(trigger));
            }

            if (string.IsNullOrWhiteSpace(trigger))
            {
                throw new ArgumentException("CharacterEffectEntryDto.Trigger cannot be empty or whitespace.", nameof(trigger));
            }

            if (trigger.IndexOf(ForbiddenTriangleSymbol) >= 0)
            {
                throw new ArgumentException("CharacterEffectEntryDto.Trigger cannot contain forbidden symbol U+25B6.", nameof(trigger));
            }

            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            if (string.IsNullOrWhiteSpace(target))
            {
                throw new ArgumentException("CharacterEffectEntryDto.Target cannot be empty or whitespace.", nameof(target));
            }

            if (target.IndexOf(ForbiddenTriangleSymbol) >= 0)
            {
                throw new ArgumentException("CharacterEffectEntryDto.Target cannot contain forbidden symbol U+25B6.", nameof(target));
            }

            if (effect == null)
            {
                throw new ArgumentNullException(nameof(effect));
            }

            if (string.IsNullOrWhiteSpace(effect))
            {
                throw new ArgumentException("CharacterEffectEntryDto.Effect cannot be empty or whitespace.", nameof(effect));
            }

            if (effect.IndexOf(ForbiddenTriangleSymbol) >= 0)
            {
                throw new ArgumentException("CharacterEffectEntryDto.Effect cannot contain forbidden symbol U+25B6.", nameof(effect));
            }

            if (!string.IsNullOrWhiteSpace(condition) && condition.IndexOf(ForbiddenTriangleSymbol) >= 0)
            {
                throw new ArgumentException("CharacterEffectEntryDto.Condition cannot contain forbidden symbol U+25B6.", nameof(condition));
            }

            if (value.HasValue && (double.IsNaN(value.Value) || double.IsInfinity(value.Value)))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value.Value,
                    "CharacterEffectEntryDto.Value must be a finite number when specified.");
            }

            ElementTypeUtility.Validate(element, nameof(element));

            _trigger = trigger.Trim();
            _condition = string.IsNullOrWhiteSpace(condition) ? null : condition.Trim();
            _target = target.Trim();
            _effect = effect.Trim();
            _value = value;
            _element = element;
            _keywords = NormalizeKeywords(keywords);
        }

        internal static IReadOnlyList<CharacterEffectEntryDto> NormalizeList(
            IReadOnlyList<CharacterEffectEntryDto> source,
            string paramName)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<CharacterEffectEntryDto>();
            }

            var copy = new CharacterEffectEntryDto[source.Count];
            for (int i = 0; i < source.Count; i++)
            {
                if (source[i] == null)
                {
                    throw new ArgumentException($"{paramName} cannot contain null entries.", paramName);
                }

                copy[i] = source[i];
            }

            return Array.AsReadOnly(copy);
        }

        private static IReadOnlyList<string> NormalizeKeywords(IReadOnlyList<string> source)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<string>();
            }

            var copy = new string[source.Count];
            for (int i = 0; i < source.Count; i++)
            {
                string item = source[i];
                if (string.IsNullOrWhiteSpace(item))
                {
                    throw new ArgumentException("CharacterEffectEntryDto.Keywords cannot contain null or whitespace entries.", nameof(source));
                }

                if (item.IndexOf(ForbiddenTriangleSymbol) >= 0)
                {
                    throw new ArgumentException("CharacterEffectEntryDto.Keywords cannot contain forbidden symbol U+25B6.", nameof(source));
                }

                copy[i] = item.Trim();
            }

            return Array.AsReadOnly(copy);
        }
    }

    /// <summary>
    /// 大招技能 DTO（不可变只读值对象，对应 JSON 中的 ultimate 节点）。
    /// </summary>
    public sealed class UltimateDto
    {
        private readonly string _name;
        private readonly string _description;
        private readonly double _multiplier;
        private readonly IReadOnlyList<CharacterEffectEntryDto> _effects;
        private readonly AttackTargetPattern? _targetPattern;
        private readonly SkillMultiplierMode _multiplierMode;

        public string Name => _name;
        public string Description => _description;
        public double Multiplier => _multiplier;
        public IReadOnlyList<CharacterEffectEntryDto> Effects => _effects;

        /// <summary>可选大招索敌模式（null 表示沿用既有默认单体索敌）。</summary>
        public AttackTargetPattern? TargetPattern => _targetPattern;

        /// <summary>可选大招倍率分配模式（默认 PerTarget）。</summary>
        public SkillMultiplierMode MultiplierMode => _multiplierMode;

        public UltimateDto(
            string name,
            string description,
            double multiplier = 1.0,
            IReadOnlyList<CharacterEffectEntryDto> effects = null,
            AttackTargetPattern? targetPattern = null,
            SkillMultiplierMode multiplierMode = SkillMultiplierMode.PerTarget)
        {
            if (name == null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("UltimateDto.Name cannot be empty or whitespace.", nameof(name));
            }

            if (description == null)
            {
                throw new ArgumentNullException(nameof(description));
            }

            if (string.IsNullOrWhiteSpace(description))
            {
                throw new ArgumentException("UltimateDto.Description cannot be empty or whitespace.", nameof(description));
            }

            if (double.IsNaN(multiplier) || double.IsInfinity(multiplier) || multiplier < 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(multiplier),
                    multiplier,
                    "UltimateDto.Multiplier must be a non-negative finite number.");
            }

            if (targetPattern.HasValue && !Enum.IsDefined(typeof(AttackTargetPattern), targetPattern.Value))
            {
                throw new ArgumentOutOfRangeException(nameof(targetPattern), targetPattern.Value, "Invalid AttackTargetPattern.");
            }

            if (!Enum.IsDefined(typeof(SkillMultiplierMode), multiplierMode))
            {
                throw new ArgumentOutOfRangeException(nameof(multiplierMode), multiplierMode, "Invalid SkillMultiplierMode.");
            }

            _name = name.Trim();
            _description = description.Trim();
            _multiplier = multiplier;
            _effects = CharacterEffectEntryDto.NormalizeList(effects, nameof(effects));
            _targetPattern = targetPattern;
            _multiplierMode = multiplierMode;
        }
    }

    /// <summary>
    /// 三层被动结构 DTO（不可变只读值对象，对应 JSON 中的 passive 节点）。
    /// name 与 roleLayer 允许为 null（反序列化及转为 CharacterDefinition 时按职业默认回退）。
    /// </summary>
    public sealed class PassiveLayersDto
    {
        public static readonly PassiveLayersDto Empty = new PassiveLayersDto(null, null, string.Empty, string.Empty);

        private readonly string _name;
        private readonly string _roleLayer;
        private readonly string _persistentLayer;
        private readonly string _triggerLayer;
        private readonly IReadOnlyList<CharacterEffectEntryDto> _effects;

        /// <summary>被动技能名称；null 表示回退到职业默认被动名。</summary>
        public string Name => _name;

        /// <summary>被动第一层（共有职业层）；null 表示回退到职业默认文案。</summary>
        public string RoleLayer => _roleLayer;

        /// <summary>被动第二层（长期共有效果层）；未填写时为空字符串。</summary>
        public string PersistentLayer => _persistentLayer;

        /// <summary>被动第三层（条件触发专属层）；未填写时为空字符串。</summary>
        public string TriggerLayer => _triggerLayer;

        /// <summary>被动结构化效果列表（Schema v2 可选字段，默认空只读列表）。</summary>
        public IReadOnlyList<CharacterEffectEntryDto> Effects => _effects;

        public PassiveLayersDto(
            string name = null,
            string roleLayer = null,
            string persistentLayer = null,
            string triggerLayer = null,
            IReadOnlyList<CharacterEffectEntryDto> effects = null)
        {
            _name = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
            _roleLayer = string.IsNullOrWhiteSpace(roleLayer) ? null : roleLayer.Trim();
            _persistentLayer = string.IsNullOrWhiteSpace(persistentLayer) ? string.Empty : persistentLayer.Trim();
            _triggerLayer = string.IsNullOrWhiteSpace(triggerLayer) ? string.Empty : triggerLayer.Trim();
            _effects = CharacterEffectEntryDto.NormalizeList(effects, nameof(effects));
        }
    }

    /// <summary>
    /// 角色专有词条 DTO（不可变只读值对象，对应 JSON 中的 customKeywords 数组元素）。
    /// </summary>
    public sealed class CustomKeywordDto
    {
        private readonly string _name;
        private readonly string _description;

        public string Name => _name;
        public string Description => _description;

        public CustomKeywordDto(string name, string description)
        {
            var validated = new CharacterCustomKeyword(name, description);
            _name = validated.Name;
            _description = validated.Description;
        }

        public CharacterCustomKeyword ToCustomKeyword()
        {
            return new CharacterCustomKeyword(_name, _description);
        }

        public static CustomKeywordDto FromCustomKeyword(CharacterCustomKeyword keyword)
        {
            if (keyword == null)
            {
                throw new ArgumentNullException(nameof(keyword));
            }

            return new CustomKeywordDto(keyword.Name, keyword.Description);
        }
    }

    /// <summary>
    /// 角色针对特定怪物或房间的精准叙事触发短句 DTO（T48/T49 可选契约，不可变只读，零 UnityEngine 依赖）。
    /// </summary>
    public sealed class DialogueSpecificTriggerDto
    {
        private const char ForbiddenTriangleSymbol = '\u25B6';

        private readonly string _targetId;
        private readonly string _timing;
        private readonly string _line;

        public string TargetId => _targetId;
        public string Timing => _timing;
        public string Line => _line;

        public DialogueSpecificTriggerDto(string targetId, string timing, string line)
        {
            if (string.IsNullOrWhiteSpace(targetId))
            {
                throw new ArgumentException("DialogueSpecificTriggerDto.TargetId cannot be null or whitespace.", nameof(targetId));
            }

            if (string.IsNullOrWhiteSpace(timing))
            {
                throw new ArgumentException("DialogueSpecificTriggerDto.Timing cannot be null or whitespace.", nameof(timing));
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                throw new ArgumentException("DialogueSpecificTriggerDto.Line cannot be null or whitespace.", nameof(line));
            }

            if (targetId.IndexOf(ForbiddenTriangleSymbol) >= 0)
            {
                throw new ArgumentException("DialogueSpecificTriggerDto.TargetId cannot contain forbidden symbol U+25B6.", nameof(targetId));
            }

            if (timing.IndexOf(ForbiddenTriangleSymbol) >= 0)
            {
                throw new ArgumentException("DialogueSpecificTriggerDto.Timing cannot contain forbidden symbol U+25B6.", nameof(timing));
            }

            if (line.IndexOf(ForbiddenTriangleSymbol) >= 0)
            {
                throw new ArgumentException("DialogueSpecificTriggerDto.Line cannot contain forbidden symbol U+25B6.", nameof(line));
            }

            _targetId = targetId.Trim();
            _timing = timing.Trim();
            _line = line.Trim();
        }
    }

    /// <summary>
    /// 角色轻量叙事短句钩子 DTO（T48/T49 可选契约，不可变只读，零 UnityEngine 依赖）。
    /// </summary>
    public sealed class CharacterDialogueHooksDto
    {
        private const char ForbiddenTriangleSymbol = '\u25B6';

        public static readonly CharacterDialogueHooksDto Empty = new CharacterDialogueHooksDto();

        private readonly IReadOnlyList<string> _onEncounter;
        private readonly IReadOnlyList<string> _onBattleStart;
        private readonly IReadOnlyList<string> _onPostBattle;
        private readonly IReadOnlyList<string> _onResonance;
        private readonly IReadOnlyList<DialogueSpecificTriggerDto> _specificTriggers;

        public IReadOnlyList<string> OnEncounter => _onEncounter;
        public IReadOnlyList<string> OnBattleStart => _onBattleStart;
        public IReadOnlyList<string> OnPostBattle => _onPostBattle;
        public IReadOnlyList<string> OnResonance => _onResonance;
        public IReadOnlyList<DialogueSpecificTriggerDto> SpecificTriggers => _specificTriggers;

        public bool IsEmpty =>
            _onEncounter.Count == 0
            && _onBattleStart.Count == 0
            && _onPostBattle.Count == 0
            && _onResonance.Count == 0
            && _specificTriggers.Count == 0;

        public CharacterDialogueHooksDto(
            IReadOnlyList<string> onEncounter = null,
            IReadOnlyList<string> onBattleStart = null,
            IReadOnlyList<string> onPostBattle = null,
            IReadOnlyList<string> onResonance = null,
            IReadOnlyList<DialogueSpecificTriggerDto> specificTriggers = null)
        {
            _onEncounter = NormalizeLines(onEncounter, nameof(onEncounter));
            _onBattleStart = NormalizeLines(onBattleStart, nameof(onBattleStart));
            _onPostBattle = NormalizeLines(onPostBattle, nameof(onPostBattle));
            _onResonance = NormalizeLines(onResonance, nameof(onResonance));
            _specificTriggers = NormalizeTriggers(specificTriggers, nameof(specificTriggers));
        }

        private static IReadOnlyList<string> NormalizeLines(IReadOnlyList<string> source, string paramName)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<string>();
            }

            var copy = new string[source.Count];
            for (int i = 0; i < source.Count; i++)
            {
                string line = source[i];
                if (string.IsNullOrWhiteSpace(line))
                {
                    throw new ArgumentException($"{paramName} cannot contain null or whitespace entries.", paramName);
                }

                if (line.IndexOf(ForbiddenTriangleSymbol) >= 0)
                {
                    throw new ArgumentException($"{paramName} cannot contain forbidden symbol U+25B6.", paramName);
                }

                copy[i] = line.Trim();
            }

            return Array.AsReadOnly(copy);
        }

        private static IReadOnlyList<DialogueSpecificTriggerDto> NormalizeTriggers(
            IReadOnlyList<DialogueSpecificTriggerDto> source,
            string paramName)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<DialogueSpecificTriggerDto>();
            }

            var copy = new DialogueSpecificTriggerDto[source.Count];
            for (int i = 0; i < source.Count; i++)
            {
                if (source[i] == null)
                {
                    throw new ArgumentException($"{paramName} cannot contain null entries.", paramName);
                }

                copy[i] = source[i];
            }

            return Array.AsReadOnly(copy);
        }
    }

    /// <summary>
    /// 角色外部 JSON 数据传输对象（对齐 Character_Creation_Template v2.2 与 T22 可空覆写语义）。
    /// 可无损转换为 <see cref="CharacterDefinition"/>、<see cref="CharacterProfile"/> 与 <see cref="Draft.UnitTemplate"/>。
    /// </summary>
    public sealed class CharacterProfileDto
    {
        public const int CurrentSchemaVersion = 2;

        private readonly int _schemaVersion;
        private readonly string _unitId;
        private readonly string _displayName;
        private readonly string _title;
        private readonly TeamSide _teamSide;
        private readonly bool _isPlayerRoster;
        private readonly RoleType _roleType;
        private readonly AdvancedRoleFlags _advancedRoleFlags;
        private readonly RarityTier _rarity;
        private readonly ElementType _element;
        private readonly int _maxHp;
        private readonly int _attack;
        private readonly int _defense;
        private readonly int _speed;
        private readonly BasicAttackDto _basicAttack;
        private readonly UltimateDto _ultimate;
        private readonly PassiveLayersDto _passive;
        private readonly double? _critRate;
        private readonly double? _critResist;
        private readonly double? _blockRate;
        private readonly double? _pierceRate;
        private readonly int? _maxUltimatePoints;
        private readonly IReadOnlyList<CustomKeywordDto> _customKeywords;
        private readonly IReadOnlyList<CharacterEffectEntryDto> _effects;
        private readonly string _faction;
        private readonly string _originTag;
        private readonly CharacterDialogueHooksDto _dialogueHooks;

        public int SchemaVersion => _schemaVersion;
        public string UnitId => _unitId;
        public string DisplayName => _displayName;
        public string Title => _title;
        public TeamSide TeamSide => _teamSide;
        public bool IsPlayerRoster => _isPlayerRoster;
        public RoleType RoleType => _roleType;
        public AdvancedRoleFlags AdvancedRoleFlags => _advancedRoleFlags;
        public RarityTier Rarity => _rarity;
        public ElementType Element => _element;
        public int MaxHp => _maxHp;
        public int Attack => _attack;
        public int Defense => _defense;
        public int Speed => _speed;
        public BasicAttackDto BasicAttack => _basicAttack;
        public UltimateDto Ultimate => _ultimate;
        public PassiveLayersDto Passive => _passive;
        public double? CritRate => _critRate;
        public double? CritResist => _critResist;
        public double? BlockRate => _blockRate;
        public double? PierceRate => _pierceRate;
        public int? MaxUltimatePoints => _maxUltimatePoints;
        public IReadOnlyList<CustomKeywordDto> CustomKeywords => _customKeywords;
        public IReadOnlyList<CharacterEffectEntryDto> Effects => _effects;

        /// <summary>角色/怪物世界观阵营标识（T48/T49 可选字段，缺省为 null）。</summary>
        public string Faction => _faction;

        /// <summary>角色出身/构体谱系标签（T48/T49 可选字段，缺省为 null）。</summary>
        public string OriginTag => _originTag;

        /// <summary>角色轻量叙事短句钩子（T48/T49 可选字段，缺省为 null）。</summary>
        public CharacterDialogueHooksDto DialogueHooks => _dialogueHooks;

        public CharacterProfileDto(
            string unitId,
            string displayName,
            string title,
            RoleType roleType,
            RarityTier rarity,
            int maxHp,
            int attack,
            int defense,
            int speed,
            BasicAttackDto basicAttack,
            UltimateDto ultimate,
            PassiveLayersDto passive = null,
            ElementType element = ElementType.None,
            double? critRate = null,
            double? critResist = null,
            double? blockRate = null,
            double? pierceRate = null,
            int? maxUltimatePoints = null,
            IReadOnlyList<CustomKeywordDto> customKeywords = null,
            TeamSide teamSide = TeamSide.Player,
            bool? isPlayerRoster = null,
            int schemaVersion = CurrentSchemaVersion,
            IReadOnlyList<CharacterEffectEntryDto> effects = null,
            AdvancedRoleFlags advancedRoleFlags = AdvancedRoleFlags.None,
            string faction = null,
            string originTag = null,
            CharacterDialogueHooksDto dialogueHooks = null)
        {
            if (schemaVersion < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(schemaVersion), schemaVersion, "SchemaVersion must be at least 1.");
            }

            if (unitId == null)
            {
                throw new ArgumentNullException(nameof(unitId));
            }

            if (string.IsNullOrWhiteSpace(unitId))
            {
                throw new ArgumentException("UnitId cannot be empty or whitespace.", nameof(unitId));
            }

            if (displayName == null)
            {
                throw new ArgumentNullException(nameof(displayName));
            }

            if (string.IsNullOrWhiteSpace(displayName))
            {
                throw new ArgumentException("DisplayName cannot be empty or whitespace.", nameof(displayName));
            }

            if (title == null)
            {
                throw new ArgumentNullException(nameof(title));
            }

            if (string.IsNullOrWhiteSpace(title))
            {
                throw new ArgumentException("Title cannot be empty or whitespace.", nameof(title));
            }

            if (!Enum.IsDefined(typeof(TeamSide), teamSide))
            {
                throw new ArgumentOutOfRangeException(nameof(teamSide), teamSide, "Invalid TeamSide.");
            }

            if (!Enum.IsDefined(typeof(RoleType), roleType))
            {
                throw new ArgumentOutOfRangeException(nameof(roleType), roleType, "Invalid RoleType.");
            }

            RarityTierUtility.Validate(rarity, nameof(rarity));
            ElementTypeUtility.Validate(element, nameof(element));
            AdvancedRoleFlagsUtility.Validate(advancedRoleFlags, nameof(advancedRoleFlags));

            if (maxHp < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxHp), maxHp, "MaxHp cannot be negative.");
            }

            if (attack < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(attack), attack, "Attack cannot be negative.");
            }

            if (defense < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(defense), defense, "Defense cannot be negative.");
            }

            if (speed < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(speed), speed, "Speed cannot be negative.");
            }

            if (basicAttack == null)
            {
                throw new ArgumentNullException(nameof(basicAttack));
            }

            if (ultimate == null)
            {
                throw new ArgumentNullException(nameof(ultimate));
            }

            ValidateOptionalRate(critRate, nameof(critRate));
            ValidateOptionalRate(critResist, nameof(critResist));
            ValidateOptionalRate(blockRate, nameof(blockRate));
            ValidateOptionalRate(pierceRate, nameof(pierceRate));
            if (maxUltimatePoints.HasValue && maxUltimatePoints.Value < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxUltimatePoints),
                    maxUltimatePoints.Value,
                    "MaxUltimatePoints must be at least 1.");
            }

            _schemaVersion = schemaVersion;
            _unitId = unitId.Trim();
            _displayName = displayName.Trim();
            _title = title.Trim();
            _teamSide = teamSide;
            _isPlayerRoster = isPlayerRoster ?? (teamSide == TeamSide.Player);
            _roleType = roleType;
            _advancedRoleFlags = advancedRoleFlags;
            _rarity = rarity;
            _element = element;
            _maxHp = maxHp;
            _attack = attack;
            _defense = defense;
            _speed = speed;
            _basicAttack = basicAttack;
            _ultimate = ultimate;
            _passive = passive ?? PassiveLayersDto.Empty;
            _critRate = critRate;
            _critResist = critResist;
            _blockRate = blockRate;
            _pierceRate = pierceRate;
            _maxUltimatePoints = maxUltimatePoints;
            _customKeywords = NormalizeCustomKeywords(customKeywords);
            _effects = CharacterEffectEntryDto.NormalizeList(effects, nameof(effects));
            _faction = NormalizeOptionalNarrativeTag(faction, nameof(faction));
            _originTag = NormalizeOptionalNarrativeTag(originTag, nameof(originTag));
            _dialogueHooks = dialogueHooks;
        }

        /// <summary>转换为领域模型 <see cref="CharacterDefinition"/>（自动应用职业默认被动与专有词条校验）。</summary>
        public CharacterDefinition ToCharacterDefinition()
        {
            CharacterCustomKeyword[] customKeywords = null;
            if (_customKeywords.Count > 0)
            {
                customKeywords = new CharacterCustomKeyword[_customKeywords.Count];
                for (int i = 0; i < _customKeywords.Count; i++)
                {
                    customKeywords[i] = _customKeywords[i].ToCustomKeyword();
                }
            }

            return new CharacterDefinition(
                unitId: _unitId,
                displayName: _displayName,
                title: _title,
                roleType: _roleType,
                rarity: _rarity,
                maxHp: _maxHp,
                attack: _attack,
                defense: _defense,
                speed: _speed,
                basicAttackName: _basicAttack.Name,
                basicAttackDescription: _basicAttack.Description,
                ultimateName: _ultimate.Name,
                ultimateDescription: _ultimate.Description,
                passivePersistentLayer: _passive.PersistentLayer,
                passiveTriggerLayer: _passive.TriggerLayer,
                passiveName: _passive.Name,
                passiveRoleLayer: _passive.RoleLayer,
                element: _element,
                basicAttackMultiplier: _basicAttack.Multiplier,
                ultimateMultiplier: _ultimate.Multiplier,
                critRate: _critRate,
                critResist: _critResist,
                blockRate: _blockRate,
                pierceRate: _pierceRate,
                maxUltimatePoints: _maxUltimatePoints,
                customKeywords: customKeywords,
                ultimateEffects: _ultimate.Effects,
                passiveEffects: _passive.Effects,
                effects: _effects,
                basicAttackEffects: _basicAttack.Effects,
                advancedRoleFlags: _advancedRoleFlags,
                basicAttackTargetPattern: _basicAttack.TargetPattern,
                basicAttackMultiplierMode: _basicAttack.MultiplierMode,
                ultimateTargetPattern: _ultimate.TargetPattern,
                ultimateMultiplierMode: _ultimate.MultiplierMode,
                faction: _faction,
                originTag: _originTag,
                dialogueHooks: _dialogueHooks);
        }

        /// <summary>从领域模型 <see cref="CharacterDefinition"/> 构建 DTO。</summary>
        public static CharacterProfileDto FromCharacterDefinition(
            CharacterDefinition definition,
            TeamSide teamSide = TeamSide.Player,
            bool? isPlayerRoster = null)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            CustomKeywordDto[] customKeywordDtos = null;
            if (definition.CustomKeywords.Count > 0)
            {
                customKeywordDtos = new CustomKeywordDto[definition.CustomKeywords.Count];
                for (int i = 0; i < definition.CustomKeywords.Count; i++)
                {
                    customKeywordDtos[i] = CustomKeywordDto.FromCustomKeyword(definition.CustomKeywords[i]);
                }
            }

            string defaultPassiveName = CharacterDefinition.GetDefaultRolePassiveName(definition.RoleType);
            string defaultRoleLayer = CharacterDefinition.GetDefaultRolePassiveLayerText(definition.RoleType);

            string dtoPassiveName = StringComparer.Ordinal.Equals(definition.PassiveName, defaultPassiveName)
                ? null
                : definition.PassiveName;
            string dtoRoleLayer = StringComparer.Ordinal.Equals(definition.PassiveRoleLayer, defaultRoleLayer)
                ? null
                : definition.PassiveRoleLayer;

            return new CharacterProfileDto(
                unitId: definition.UnitId,
                displayName: definition.DisplayName,
                title: definition.Title,
                roleType: definition.RoleType,
                rarity: definition.Rarity,
                maxHp: definition.MaxHp,
                attack: definition.Attack,
                defense: definition.Defense,
                speed: definition.Speed,
                basicAttack: new BasicAttackDto(
                    definition.BasicAttackName,
                    definition.BasicAttackDescription,
                    definition.BasicAttackMultiplier,
                    definition.BasicAttackEffects,
                    definition.BasicAttackTargetPattern,
                    definition.BasicAttackMultiplierMode),
                ultimate: new UltimateDto(
                    definition.UltimateName,
                    definition.UltimateDescription,
                    definition.UltimateMultiplier,
                    definition.UltimateEffects,
                    definition.UltimateTargetPattern,
                    definition.UltimateMultiplierMode),
                passive: new PassiveLayersDto(
                    name: dtoPassiveName,
                    roleLayer: dtoRoleLayer,
                    persistentLayer: definition.PassivePersistentLayer,
                    triggerLayer: definition.PassiveTriggerLayer,
                    effects: definition.PassiveEffects),
                element: definition.Element,
                critRate: definition.CritRate,
                critResist: definition.CritResist,
                blockRate: definition.BlockRate,
                pierceRate: definition.PierceRate,
                maxUltimatePoints: definition.MaxUltimatePoints,
                customKeywords: customKeywordDtos,
                teamSide: teamSide,
                isPlayerRoster: isPlayerRoster,
                schemaVersion: CurrentSchemaVersion,
                effects: definition.Effects,
                advancedRoleFlags: definition.AdvancedRoleFlags,
                faction: definition.Faction,
                originTag: definition.OriginTag,
                dialogueHooks: definition.DialogueHooks);
        }

        private static IReadOnlyList<CustomKeywordDto> NormalizeCustomKeywords(IReadOnlyList<CustomKeywordDto> source)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<CustomKeywordDto>();
            }

            var copy = new CustomKeywordDto[source.Count];
            var domainList = new CharacterCustomKeyword[source.Count];
            for (int i = 0; i < source.Count; i++)
            {
                CustomKeywordDto item = source[i];
                if (item == null)
                {
                    throw new ArgumentException("CustomKeywords cannot contain null entries.", nameof(source));
                }

                copy[i] = item;
                domainList[i] = item.ToCustomKeyword();
            }

            // 复用领域层校验（禁止同角色内重名与全局 KeywordCatalog 冲突）
            CharacterCustomKeyword.NormalizeAndValidateList(domainList, nameof(source));
            return Array.AsReadOnly(copy);
        }

        private static void ValidateOptionalRate(double? rate, string paramName)
        {
            if (!rate.HasValue)
            {
                return;
            }

            double value = rate.Value;
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0.0 || value > 1.0)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    value,
                    $"{paramName} must be a finite probability within [0.0, 1.0].");
            }
        }

        private static string NormalizeOptionalNarrativeTag(string value, string paramName)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            if (value.IndexOf('\u25B6') >= 0)
            {
                throw new ArgumentException($"{paramName} cannot contain forbidden symbol U+25B6.", paramName);
            }

            return value.Trim();
        }
    }
}
