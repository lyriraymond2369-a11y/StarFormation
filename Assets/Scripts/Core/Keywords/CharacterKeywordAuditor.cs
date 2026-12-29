using System;
using System.Collections.Generic;
using System.Text;
using StarGrid.Core.Character;
using StarGrid.Core.Effects;

namespace StarGrid.Core.Keywords
{
    /// <summary>
    /// 角色技能/被动文案中 【...】 词条令牌的比对分类状态。
    /// </summary>
    public enum KeywordAuditStatus
    {
        /// <summary>已注册于 KeywordCatalog 且已接入 EffectDefinition 或战斗管线内置结算机制。</summary>
        RegisteredImplemented = 0,

        /// <summary>已注册于 KeywordCatalog，但属于回合概念、职业标签或仅文案占位（不报错误）。</summary>
        RegisteredTextOnly = 1,

        /// <summary>未在 KeywordCatalog 中注册，或携带非法参数后缀（判定为错误）。</summary>
        UnknownToken = 2,

        /// <summary>角色自带的专有词条（已登记于角色 CustomKeywords 中，不报错误）。</summary>
        RegisteredCustom = 3
    }

    /// <summary>
    /// 单个 【...】 词条令牌的只读比对结果条目。
    /// </summary>
    public sealed class KeywordAuditFinding
    {
        private readonly string _fieldName;
        private readonly string _rawToken;
        private readonly KeywordAuditStatus _status;
        private readonly string _keywordId;
        private readonly IReadOnlyList<string> _suggestions;
        private readonly string _message;

        /// <summary>来源字段名（如 普攻 / 大招 / 被动-职业层 / 被动-长期层 / 被动-触发层）。</summary>
        public string FieldName => _fieldName;

        /// <summary>原始令牌文本（如 【护盾-200】、【回血-20】）。</summary>
        public string RawToken => _rawToken;

        /// <summary>令牌分类状态。</summary>
        public KeywordAuditStatus Status => _status;

        /// <summary>命中目录时的词条唯一 ID；未命中时为空串。</summary>
        public string KeywordId => _keywordId;

        /// <summary>用于拼写/别名纠错或参数修正的只读候选推荐列表。</summary>
        public IReadOnlyList<string> Suggestions => _suggestions;

        /// <summary>简明中文比对原因说明。</summary>
        public string Message => _message;

        public KeywordAuditFinding(
            string fieldName,
            string rawToken,
            KeywordAuditStatus status,
            string keywordId = "",
            IReadOnlyList<string> suggestions = null,
            string message = "")
        {
            if (!Enum.IsDefined(typeof(KeywordAuditStatus), status))
            {
                throw new ArgumentOutOfRangeException(nameof(status), status, "Invalid KeywordAuditStatus.");
            }

            _fieldName = string.IsNullOrWhiteSpace(fieldName) ? "文本" : fieldName.Trim();
            _rawToken = rawToken ?? string.Empty;
            _status = status;
            _keywordId = string.IsNullOrWhiteSpace(keywordId) ? string.Empty : keywordId.Trim();
            _message = message ?? string.Empty;

            if (suggestions == null || suggestions.Count == 0)
            {
                _suggestions = Array.Empty<string>();
            }
            else
            {
                var copy = new List<string>(suggestions.Count);
                for (int i = 0; i < suggestions.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(suggestions[i]))
                    {
                        copy.Add(suggestions[i].Trim());
                    }
                }

                _suggestions = copy.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(copy.ToArray());
            }
        }
    }

    /// <summary>
    /// 单角色或单段文本的只读词条比对汇总报告。
    /// </summary>
    public sealed class CharacterKeywordAuditReport
    {
        private const char ForbiddenPlayTriangle = (char)0x25B6;

        private readonly string _unitId;
        private readonly string _displayName;
        private readonly IReadOnlyList<KeywordAuditFinding> _findings;
        private readonly IReadOnlyList<string> _bareKeywordWarnings;
        private readonly IReadOnlyList<string> _forbiddenSymbolWarnings;
        private readonly int _implementedCount;
        private readonly int _textOnlyCount;
        private readonly int _unknownCount;
        private readonly int _customCount;

        /// <summary>角色唯一 ID（审计纯文本时为空串）。</summary>
        public string UnitId => _unitId;

        /// <summary>角色显示名称（审计纯文本时为空串）。</summary>
        public string DisplayName => _displayName;

        /// <summary>全部 【...】 令牌的比对结果列表（只读）。</summary>
        public IReadOnlyList<KeywordAuditFinding> Findings => _findings;

        /// <summary>正文（剥离 【...】 后）检测到的裸关键词提示列表（只读）。</summary>
        public IReadOnlyList<string> BareKeywordWarnings => _bareKeywordWarnings;

        /// <summary>检测到的禁用符号告警列表（只读）。</summary>
        public IReadOnlyList<string> ForbiddenSymbolWarnings => _forbiddenSymbolWarnings;

        /// <summary>已注册且已实装令牌数。</summary>
        public int ImplementedCount => _implementedCount;

        /// <summary>已注册但仅文案/概念占位令牌数。</summary>
        public int TextOnlyCount => _textOnlyCount;

        /// <summary>未识别或非法参数令牌数。</summary>
        public int UnknownCount => _unknownCount;

        /// <summary>角色自带的专有词条令牌数（RegisteredCustom）。</summary>
        public int CustomCount => _customCount;

        /// <summary>是否存在阻断性错误（存在 UnknownToken 或 ForbiddenSymbolWarnings 时为 true）。</summary>
        public bool HasErrors => _unknownCount > 0 || _forbiddenSymbolWarnings.Count > 0;

        public CharacterKeywordAuditReport(
            string unitId,
            string displayName,
            IReadOnlyList<KeywordAuditFinding> findings,
            IReadOnlyList<string> bareKeywordWarnings,
            IReadOnlyList<string> forbiddenSymbolWarnings)
        {
            _unitId = string.IsNullOrWhiteSpace(unitId) ? string.Empty : unitId.Trim();
            _displayName = string.IsNullOrWhiteSpace(displayName) ? string.Empty : displayName.Trim();

            if (findings == null || findings.Count == 0)
            {
                _findings = Array.Empty<KeywordAuditFinding>();
            }
            else
            {
                var findingCopy = new KeywordAuditFinding[findings.Count];
                int impl = 0;
                int textOnly = 0;
                int unknown = 0;
                int custom = 0;
                for (int i = 0; i < findings.Count; i++)
                {
                    KeywordAuditFinding item = findings[i]
                        ?? throw new ArgumentException("Findings cannot contain null.", nameof(findings));
                    findingCopy[i] = item;
                    switch (item.Status)
                    {
                        case KeywordAuditStatus.RegisteredImplemented:
                            impl++;
                            break;
                        case KeywordAuditStatus.RegisteredTextOnly:
                            textOnly++;
                            break;
                        case KeywordAuditStatus.UnknownToken:
                            unknown++;
                            break;
                        case KeywordAuditStatus.RegisteredCustom:
                            custom++;
                            break;
                    }
                }

                _findings = Array.AsReadOnly(findingCopy);
                _implementedCount = impl;
                _textOnlyCount = textOnly;
                _unknownCount = unknown;
                _customCount = custom;
            }

            _bareKeywordWarnings = CopyWarnings(bareKeywordWarnings);
            _forbiddenSymbolWarnings = CopyWarnings(forbiddenSymbolWarnings);
        }

        /// <summary>输出清晰可读的多行中文比对报告（严禁包含禁用三角符号）。</summary>
        public string FormatSummary()
        {
            var sb = new StringBuilder();
            string headerLabel = BuildHeaderLabel();
            string statusTag = HasErrors ? "[存在错误]" : "[通过]";

            sb.Append(statusTag)
              .Append(' ')
              .Append(headerLabel)
              .Append(" | 已实装:")
              .Append(_implementedCount)
              .Append(" | 仅文案:")
              .Append(_textOnlyCount);

            if (_customCount > 0)
            {
                sb.Append(" | 专有:").Append(_customCount);
            }

            sb.Append(" | 未识别:")
              .Append(_unknownCount)
              .Append(" | 裸词提示:")
              .Append(_bareKeywordWarnings.Count)
              .Append(" | 禁用符号:")
              .Append(_forbiddenSymbolWarnings.Count);

            for (int i = 0; i < _findings.Count; i++)
            {
                KeywordAuditFinding finding = _findings[i];
                if (finding.Status != KeywordAuditStatus.UnknownToken)
                {
                    continue;
                }

                sb.AppendLine();
                sb.Append("  [错误] ")
                  .Append(finding.FieldName)
                  .Append(" > ")
                  .Append(finding.RawToken)
                  .Append(": ")
                  .Append(finding.Message);

                if (finding.Suggestions.Count > 0)
                {
                    sb.Append("（建议: ")
                      .Append(string.Join(" / ", finding.Suggestions))
                      .Append("）");
                }
            }

            for (int i = 0; i < _forbiddenSymbolWarnings.Count; i++)
            {
                sb.AppendLine();
                sb.Append("  [禁用符号] ").Append(_forbiddenSymbolWarnings[i]);
            }

            for (int i = 0; i < _bareKeywordWarnings.Count; i++)
            {
                sb.AppendLine();
                sb.Append("  [裸词提示] ").Append(_bareKeywordWarnings[i]);
            }

            for (int i = 0; i < _findings.Count; i++)
            {
                KeywordAuditFinding finding = _findings[i];
                if (finding.Status != KeywordAuditStatus.RegisteredTextOnly)
                {
                    continue;
                }

                sb.AppendLine();
                sb.Append("  [仅文案] ")
                  .Append(finding.FieldName)
                  .Append(" > ")
                  .Append(finding.RawToken)
                  .Append(" (")
                  .Append(finding.KeywordId)
                  .Append(')');
            }

            for (int i = 0; i < _findings.Count; i++)
            {
                KeywordAuditFinding finding = _findings[i];
                if (finding.Status != KeywordAuditStatus.RegisteredCustom)
                {
                    continue;
                }

                sb.AppendLine();
                sb.Append("  [专有] ")
                  .Append(finding.FieldName)
                  .Append(" > ")
                  .Append(finding.RawToken);
            }

            // 报告文本自身严禁出现禁用三角符号：即使来源角色名/令牌携带也统一降级为 ASCII '>'
            return sb.ToString().Replace(ForbiddenPlayTriangle, '>');
        }

        private string BuildHeaderLabel()
        {
            if (_unitId.Length > 0 && _displayName.Length > 0)
            {
                return $"{_displayName} ({_unitId})";
            }

            if (_displayName.Length > 0)
            {
                return _displayName;
            }

            if (_unitId.Length > 0)
            {
                return _unitId;
            }

            return "文本比对";
        }

        private static IReadOnlyList<string> CopyWarnings(IReadOnlyList<string> source)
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
                    copy.Add(source[i].Trim());
                }
            }

            return copy.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(copy.ToArray());
        }
    }

    /// <summary>
    /// 纯 C# 角色效果词条比对器（零 UnityEngine 依赖）：
    /// 复用 <see cref="KeywordCatalog"/> 与 <see cref="KeywordTextParser"/> 审查技能与三层被动文案中的
    /// 【...】 令牌、未加方括号的裸关键词与禁用符号，并为未识别词条提供别名/编辑距离候选推荐。
    /// </summary>
    public sealed class CharacterKeywordAuditor
    {
        private const char ForbiddenPlayTriangle = (char)0x25B6;
        private const int MaxSuggestionsPerToken = 4;
        private const int MaxLevenshteinDistance = 2;

        /// <summary>已在 BattlePipeline / CharacterBase 落地的内置机制词条 ID 集合（不含 EffectDefinition 27 项）。</summary>
        private static readonly string[] BuiltInImplementedKeywordIds =
        {
            KeywordEffectIds.ElementAttach,
            KeywordEffectIds.ElementConvert,
            KeywordEffectIds.ElementClear,
            KeywordEffectIds.Freeze,
            KeywordEffectIds.ElectroCharged,
            KeywordEffectIds.Parasite,
            KeywordEffectIds.CrystalShield,
            KeywordEffectIds.HpSupply,
            KeywordEffectIds.HpRegen,
            KeywordEffectIds.AssistAttack,
            KeywordEffectIds.AssistReserve,
            KeywordEffectIds.MultiHit,
            KeywordEffectIds.AoeExtra,
            KeywordEffectIds.FocusRedirect,
            KeywordEffectIds.PointReserve,
            KeywordEffectIds.SpiritShackle,
            KeywordEffectIds.ShackleResist,
            KeywordEffectIds.HpBoost,
            KeywordEffectIds.BlockPower,
            KeywordEffectIds.DeathRevive,
            KeywordEffectIds.Stealth,
            KeywordEffectIds.ExtraTurn,
            KeywordEffectIds.BossTrait,
            KeywordEffectIds.HealReduction,
            KeywordEffectIds.Burning,
            KeywordEffectIds.SpeedUp,
            KeywordEffectIds.SpeedDown
        };

        /// <summary>常见策划/手写别名到正式词条显示名的推荐映射。</summary>
        private static readonly Dictionary<string, string[]> AliasSuggestions =
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                { "回血", new[] { "生命补给", "生命恢复" } },
                { "治疗", new[] { "生命补给", "生命恢复" } },
                { "回复", new[] { "生命补给", "生命恢复" } },
                { "回复生命", new[] { "生命补给", "生命恢复" } },
                { "生命回复", new[] { "生命补给", "生命恢复" } },
                { "护甲", new[] { "防御提升", "护盾" } },
                { "加防", new[] { "防御提升" } },
                { "防提升", new[] { "防御提升" } },
                { "破防", new[] { "防御降低" } },
                { "减防", new[] { "防御降低" } },
                { "减伤", new[] { "受伤降低", "固伤降低" } },
                { "免伤", new[] { "受伤降低" } },
                { "易伤", new[] { "受伤提升" } },
                { "增伤", new[] { "伤害提升", "固伤提升" } },
                { "加攻", new[] { "攻击提升" } },
                { "减攻", new[] { "攻击降低" } },
                { "降攻", new[] { "攻击降低" } },
                { "充能", new[] { "点数获取", "点数储备" } },
                { "回能", new[] { "点数获取" } },
                { "扣能", new[] { "点数降低" } },
                { "吸能", new[] { "点数汲取" } },
                { "偷点", new[] { "点数汲取" } },
                { "冰冻", new[] { "冻结" } },
                { "感电", new[] { "电流感应" } },
                { "嘲讽", new[] { "集中" } },
                { "援护", new[] { "集中" } },
                { "反击", new[] { "连携" } },
                { "追击", new[] { "连携", "连击" } },
                { "多段", new[] { "连击" } },
                { "群伤", new[] { "群攻" } },
                { "禁锢", new[] { "灵力枷锁" } },
                { "眩晕", new[] { "灵力枷锁", "冻结" } },
                { "免控", new[] { "枷锁抵抗" } },
                { "固伤", new[] { "固伤提升", "固伤降低" } },
                { "真伤", new[] { "固伤提升" } },
                { "加速", new[] { "速度提升" } },
                { "提速", new[] { "速度提升" } },
                { "减速", new[] { "速度降低" } },
                { "降速", new[] { "速度降低" } }
            };

        private static readonly string[] ValidElementAttachExamples =
        {
            "元素附着"
        };

        private static readonly string[] ValidElementConvertExamples =
        {
            "元素转化-水",
            "元素转化-火",
            "元素转化-风",
            "元素转化-雷",
            "元素转化-冰",
            "元素转化-草",
            "元素转化-岩"
        };

        private static readonly string[] ValidFocusModeExamples =
        {
            "集中-全体",
            "集中-横向",
            "集中-纵向"
        };

        private static readonly Lazy<CharacterKeywordAuditor> DefaultInstance =
            new Lazy<CharacterKeywordAuditor>(() => new CharacterKeywordAuditor());

        private readonly KeywordCatalog _catalog;
        private readonly KeywordTextParser _parser;
        private readonly HashSet<string> _implementedKeywordIds;
        private readonly IReadOnlyList<KeywordDefinition> _keywordsByLengthDesc;

        /// <summary>默认只读比对器单例（基于 KeywordCatalog.Default）。</summary>
        public static CharacterKeywordAuditor Default => DefaultInstance.Value;

        /// <summary>当前使用的词条目录。</summary>
        public KeywordCatalog Catalog => _catalog;

        public CharacterKeywordAuditor(
            KeywordCatalog catalog = null,
            IEnumerable<string> additionalImplementedKeywordIds = null)
        {
            _catalog = catalog ?? KeywordCatalog.Default;
            _parser = new KeywordTextParser(_catalog);
            _implementedKeywordIds = BuildImplementedKeywordIdSet(_catalog, additionalImplementedKeywordIds);
            _keywordsByLengthDesc = SortKeywordsByDisplayNameLengthDesc(_catalog.All);
        }

        /// <summary>判断指定词条 ID 是否已接入结算管线或效果定义。</summary>
        public bool IsImplementedKeyword(string keywordId)
        {
            if (string.IsNullOrWhiteSpace(keywordId))
            {
                return false;
            }

            return _implementedKeywordIds.Contains(keywordId.Trim());
        }

        /// <summary>审计单段文本中的词条令牌、裸关键词与禁用符号（可选传入角色专有词条）。</summary>
        public CharacterKeywordAuditReport AuditText(
            string text,
            string fieldName = "文本",
            IReadOnlyList<CharacterCustomKeyword> customKeywords = null)
        {
            string normalizedField = string.IsNullOrWhiteSpace(fieldName) ? "文本" : fieldName.Trim();
            var findings = new List<KeywordAuditFinding>();
            var bareWarnings = new List<string>();
            var forbiddenWarnings = new List<string>();
            IReadOnlyDictionary<string, CharacterCustomKeyword> customMap = BuildCustomKeywordMap(customKeywords);

            AuditField(normalizedField, text, findings, bareWarnings, forbiddenWarnings, customMap);

            return new CharacterKeywordAuditReport(
                unitId: string.Empty,
                displayName: string.Empty,
                findings: findings,
                bareKeywordWarnings: bareWarnings,
                forbiddenSymbolWarnings: forbiddenWarnings);
        }

        /// <summary>审计单个角色单点定义（普攻、大招、三层被动、专有词条描述及各名称字段的禁用符号）。</summary>
        public CharacterKeywordAuditReport AuditDefinition(CharacterDefinition definition)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            var findings = new List<KeywordAuditFinding>();
            var bareWarnings = new List<string>();
            var forbiddenWarnings = new List<string>();
            IReadOnlyDictionary<string, CharacterCustomKeyword> customMap =
                BuildCustomKeywordMap(definition.CustomKeywords);

            CheckForbiddenSymbols("名称", definition.DisplayName, forbiddenWarnings);
            CheckForbiddenSymbols("称号", definition.Title, forbiddenWarnings);
            CheckForbiddenSymbols("普攻名称", definition.BasicAttackName, forbiddenWarnings);
            CheckForbiddenSymbols("大招名称", definition.UltimateName, forbiddenWarnings);
            CheckForbiddenSymbols("被动名称", definition.PassiveName, forbiddenWarnings);

            AuditField("普攻", definition.BasicAttackDescription, findings, bareWarnings, forbiddenWarnings, customMap);
            AuditField("大招", definition.UltimateDescription, findings, bareWarnings, forbiddenWarnings, customMap);
            AuditField("被动-职业层", definition.PassiveRoleLayer, findings, bareWarnings, forbiddenWarnings, customMap);
            AuditField("被动-长期层", definition.PassivePersistentLayer, findings, bareWarnings, forbiddenWarnings, customMap);
            AuditField("被动-触发层", definition.PassiveTriggerLayer, findings, bareWarnings, forbiddenWarnings, customMap);
            AuditCustomKeywordDescriptions(definition.CustomKeywords, findings, bareWarnings, forbiddenWarnings, customMap);

            return new CharacterKeywordAuditReport(
                unitId: definition.UnitId,
                displayName: definition.DisplayName,
                findings: findings,
                bareKeywordWarnings: bareWarnings,
                forbiddenSymbolWarnings: forbiddenWarnings);
        }

        /// <summary>审计单个角色档案快照（普攻、大招、被动文案与专有词条描述）。</summary>
        public CharacterKeywordAuditReport AuditProfile(string unitId, CharacterProfile profile)
        {
            if (profile == null)
            {
                throw new ArgumentNullException(nameof(profile));
            }

            var findings = new List<KeywordAuditFinding>();
            var bareWarnings = new List<string>();
            var forbiddenWarnings = new List<string>();
            IReadOnlyDictionary<string, CharacterCustomKeyword> customMap =
                BuildCustomKeywordMap(profile.CustomKeywords);

            CheckForbiddenSymbols("名称", profile.DisplayName, forbiddenWarnings);
            CheckForbiddenSymbols("称号", profile.Title, forbiddenWarnings);
            CheckForbiddenSymbols("普攻名称", profile.BasicAttackName, forbiddenWarnings);
            CheckForbiddenSymbols("大招名称", profile.UltimateName, forbiddenWarnings);
            CheckForbiddenSymbols("被动名称", profile.PassiveName, forbiddenWarnings);

            AuditField("普攻", profile.BasicAttackDescription, findings, bareWarnings, forbiddenWarnings, customMap);
            AuditField("大招", profile.UltimateDescription, findings, bareWarnings, forbiddenWarnings, customMap);

            if (profile.HasStructuredPassive)
            {
                AuditField("被动-职业层", profile.PassiveRoleLayer, findings, bareWarnings, forbiddenWarnings, customMap);
                AuditField("被动-长期层", profile.PassivePersistentLayer, findings, bareWarnings, forbiddenWarnings, customMap);
                AuditField("被动-触发层", profile.PassiveTriggerLayer, findings, bareWarnings, forbiddenWarnings, customMap);
            }
            else
            {
                AuditField("被动", profile.PassiveDescription, findings, bareWarnings, forbiddenWarnings, customMap);
            }

            AuditCustomKeywordDescriptions(profile.CustomKeywords, findings, bareWarnings, forbiddenWarnings, customMap);

            return new CharacterKeywordAuditReport(
                unitId: unitId ?? string.Empty,
                displayName: profile.DisplayName,
                findings: findings,
                bareKeywordWarnings: bareWarnings,
                forbiddenSymbolWarnings: forbiddenWarnings);
        }

        /// <summary>批量审计我方角色目录中的全部登记角色。</summary>
        public IReadOnlyList<CharacterKeywordAuditReport> AuditCatalog(CharacterTemplateCatalog catalog = null)
        {
            CharacterTemplateCatalog source = catalog ?? CharacterTemplateCatalog.Default;
            if (source.Count == 0)
            {
                return Array.Empty<CharacterKeywordAuditReport>();
            }

            var reports = new CharacterKeywordAuditReport[source.Count];
            for (int i = 0; i < source.Count; i++)
            {
                reports[i] = AuditDefinition(source.All[i]);
            }

            return Array.AsReadOnly(reports);
        }

        private void AuditCustomKeywordDescriptions(
            IReadOnlyList<CharacterCustomKeyword> customKeywords,
            List<KeywordAuditFinding> findings,
            List<string> bareWarnings,
            List<string> forbiddenWarnings,
            IReadOnlyDictionary<string, CharacterCustomKeyword> customMap)
        {
            if (customKeywords == null || customKeywords.Count == 0)
            {
                return;
            }

            for (int i = 0; i < customKeywords.Count; i++)
            {
                CharacterCustomKeyword kw = customKeywords[i];
                if (kw == null)
                {
                    continue;
                }

                string fieldName = $"专有词条-{kw.Name}";
                CheckForbiddenSymbols(fieldName, kw.Name, forbiddenWarnings);
                AuditField(fieldName, kw.Description, findings, bareWarnings, forbiddenWarnings, customMap);
            }
        }

        private static IReadOnlyDictionary<string, CharacterCustomKeyword> BuildCustomKeywordMap(
            IReadOnlyList<CharacterCustomKeyword> customKeywords)
        {
            if (customKeywords == null || customKeywords.Count == 0)
            {
                return null;
            }

            var map = new Dictionary<string, CharacterCustomKeyword>(customKeywords.Count, StringComparer.Ordinal);
            for (int i = 0; i < customKeywords.Count; i++)
            {
                CharacterCustomKeyword kw = customKeywords[i];
                if (kw != null && !map.ContainsKey(kw.Name))
                {
                    map[kw.Name] = kw;
                }
            }

            return map.Count == 0 ? null : map;
        }

        private void AuditField(
            string fieldName,
            string text,
            List<KeywordAuditFinding> findings,
            List<string> bareWarnings,
            List<string> forbiddenWarnings,
            IReadOnlyDictionary<string, CharacterCustomKeyword> customKeywords = null)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            CheckForbiddenSymbols(fieldName, text, forbiddenWarnings);

            // 1) 复用 KeywordTextParser 进行词条令牌解析，确保与运行时/UI 解析口径完全一致
            KeywordParseResult parsed = _parser.Parse(text, maxExpandDepth: 0);
            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                KeywordTextToken token = parsed.Tokens[i];
                if (token.IsKeyword)
                {
                    bool hasValidElementSuffix = token.HasElementValue
                        && StringComparer.Ordinal.Equals(token.Keyword.Id, KeywordEffectIds.ElementConvert);
                    bool hasValidFocusSuffix = token.HasFocusMode
                        && StringComparer.Ordinal.Equals(token.Keyword.Id, KeywordEffectIds.FocusRedirect);
                    bool hasInvalidSuffix = token.HasValueSuffix
                        && !token.NumericValue.HasValue
                        && !hasValidElementSuffix
                        && !hasValidFocusSuffix;

                    bool requiresPositiveInt =
                        StringComparer.Ordinal.Equals(token.Keyword.Id, KeywordEffectIds.DeathRevive)
                        || StringComparer.Ordinal.Equals(token.Keyword.Id, KeywordEffectIds.BattleSurge);
                    bool missingOrNonPositiveInt = requiresPositiveInt
                        && (!token.HasValueSuffix || !token.NumericValue.HasValue || token.NumericValue.Value <= 0);

                    bool missingElementConvertSuffix =
                        StringComparer.Ordinal.Equals(token.Keyword.Id, KeywordEffectIds.ElementConvert)
                        && !token.HasElementValue;

                    if (hasInvalidSuffix || missingOrNonPositiveInt || missingElementConvertSuffix)
                    {
                        IReadOnlyList<string> suffixSuggestions = BuildSuggestionsForToken(token.Text);
                        string errorMsg = missingOrNonPositiveInt
                            ? $"词条【{token.Keyword.DisplayName}】要求携带正数参数后缀（如 【{token.Keyword.DisplayName}-30】）。"
                            : (missingElementConvertSuffix
                                ? "词条【元素转化】要求携带七元素参数后缀（如 【元素转化-火】）。"
                                : $"词条【{token.Keyword.DisplayName}】的参数后缀 '{token.RawValueSuffix}' 格式无效。");
                        findings.Add(new KeywordAuditFinding(
                            fieldName: fieldName,
                            rawToken: token.Text,
                            status: KeywordAuditStatus.UnknownToken,
                            keywordId: string.Empty,
                            suggestions: suffixSuggestions,
                            message: errorMsg));
                        continue;
                    }

                    bool isImplemented = _implementedKeywordIds.Contains(token.Keyword.Id);
                    findings.Add(new KeywordAuditFinding(
                        fieldName: fieldName,
                        rawToken: token.Text,
                        status: isImplemented
                            ? KeywordAuditStatus.RegisteredImplemented
                            : KeywordAuditStatus.RegisteredTextOnly,
                        keywordId: token.Keyword.Id,
                        suggestions: null,
                        message: isImplemented
                            ? "已注册且已接入结算机制。"
                            : "已注册（回合概念/职业标签或仅文案占位）。"));
                }
                else
                {
                    // 未被 KeywordTextParser 识别的 【...】 令牌会保留在普通文本片段中
                    ScanUnknownBracketTokens(fieldName, token.Text, findings, customKeywords);
                }
            }

            // 2) 先剥离全部 【...】 片段，再扫描剩余正文中漏加方括号的正式关键词
            string strippedText = StripBracketedSpans(text);
            ScanBareKeywords(fieldName, strippedText, bareWarnings);
        }

        private void ScanUnknownBracketTokens(
            string fieldName,
            string plainSegment,
            List<KeywordAuditFinding> findings,
            IReadOnlyDictionary<string, CharacterCustomKeyword> customKeywords = null)
        {
            if (string.IsNullOrEmpty(plainSegment))
            {
                return;
            }

            int index = 0;
            while (index < plainSegment.Length)
            {
                if (plainSegment[index] != KeywordTextParser.TokenOpenBracket)
                {
                    index++;
                    continue;
                }

                int closeIndex = FindMatchingClosingBracket(plainSegment, index);
                if (closeIndex < 0)
                {
                    index++;
                    continue;
                }

                string rawToken = plainSegment.Substring(index, closeIndex - index + 1);
                string inner = plainSegment.Substring(index + 1, closeIndex - index - 1).Trim();

                if (customKeywords != null
                    && inner.Length > 0
                    && customKeywords.TryGetValue(inner, out CharacterCustomKeyword customKw))
                {
                    findings.Add(new KeywordAuditFinding(
                        fieldName: fieldName,
                        rawToken: rawToken,
                        status: KeywordAuditStatus.RegisteredCustom,
                        keywordId: customKw.Name,
                        suggestions: null,
                        message: "已登记的角色专有词条。"));
                    index = closeIndex + 1;
                    continue;
                }

                IReadOnlyList<string> suggestions = BuildSuggestionsForToken(rawToken);
                string reason = BuildUnknownTokenReason(inner);

                findings.Add(new KeywordAuditFinding(
                    fieldName: fieldName,
                    rawToken: rawToken,
                    status: KeywordAuditStatus.UnknownToken,
                    keywordId: string.Empty,
                    suggestions: suggestions,
                    message: reason));

                index = closeIndex + 1;
            }
        }

        private string BuildUnknownTokenReason(string inner)
        {
            if (string.IsNullOrWhiteSpace(inner))
            {
                return "空词条括号，未填写有效词条名。";
            }

            int dashIndex = inner.IndexOf('-');
            if (dashIndex > 0 && dashIndex < inner.Length - 1)
            {
                string baseName = inner.Substring(0, dashIndex).Trim();
                string suffix = inner.Substring(dashIndex + 1).Trim();
                if (_catalog.TryGetByDisplayName(baseName, out KeywordDefinition def))
                {
                    if (StringComparer.Ordinal.Equals(def.Id, KeywordEffectIds.ElementAttach))
                    {
                        return $"【元素附着】已取消元素后缀，请直接写作【元素附着】（按自身局内当前属性附着），不再支持旧写法【元素附着-{suffix}】。";
                    }

                    if (StringComparer.Ordinal.Equals(def.Id, KeywordEffectIds.ElementConvert))
                    {
                        return $"【元素转化】的元素参数 '{suffix}' 非法（仅支持 水/火/风/雷/冰/草/岩）。";
                    }

                    if (StringComparer.Ordinal.Equals(def.Id, KeywordEffectIds.FocusRedirect))
                    {
                        return $"【集中】的范围参数 '{suffix}' 非法（仅支持 全体/横向/纵向）。";
                    }

                    return $"词条【{baseName}】的参数后缀 '{suffix}' 非法。";
                }
            }

            return "未在 KeywordCatalog 中找到该词条。";
        }

        private IReadOnlyList<string> BuildSuggestionsForToken(string rawToken)
        {
            if (string.IsNullOrWhiteSpace(rawToken))
            {
                return Array.Empty<string>();
            }

            string inner = rawToken.Trim();
            if (inner.Length >= 2
                && inner[0] == KeywordTextParser.TokenOpenBracket
                && inner[inner.Length - 1] == KeywordTextParser.TokenCloseBracket)
            {
                inner = inner.Substring(1, inner.Length - 2).Trim();
            }

            if (inner.Length == 0)
            {
                return Array.Empty<string>();
            }

            string baseName = inner;
            int dashIndex = inner.IndexOf('-');
            if (dashIndex > 0)
            {
                baseName = inner.Substring(0, dashIndex).Trim();
            }

            // 1) 若基础词条存在，说明是参数后缀非法，直接返回合法参数样例
            if (_catalog.TryGetByDisplayName(baseName, out KeywordDefinition knownDef))
            {
                if (StringComparer.Ordinal.Equals(knownDef.Id, KeywordEffectIds.ElementAttach))
                {
                    return Array.AsReadOnly(ValidElementAttachExamples);
                }

                if (StringComparer.Ordinal.Equals(knownDef.Id, KeywordEffectIds.ElementConvert))
                {
                    return Array.AsReadOnly(ValidElementConvertExamples);
                }

                if (StringComparer.Ordinal.Equals(knownDef.Id, KeywordEffectIds.FocusRedirect))
                {
                    return Array.AsReadOnly(ValidFocusModeExamples);
                }

                return Array.AsReadOnly(new[] { knownDef.DisplayName });
            }

            var results = new List<string>(MaxSuggestionsPerToken);
            var seen = new HashSet<string>(StringComparer.Ordinal);

            // 2) 优先命中常用别名映射表
            if (AliasSuggestions.TryGetValue(baseName, out string[] mappedAliases))
            {
                for (int i = 0; i < mappedAliases.Length && results.Count < MaxSuggestionsPerToken; i++)
                {
                    string aliasTarget = mappedAliases[i];
                    if (_catalog.TryGetByDisplayName(aliasTarget, out _) && seen.Add(aliasTarget))
                    {
                        results.Add(aliasTarget);
                    }
                }
            }

            // 3) 补充编辑距离与子串包含候选（避免 2 字词因编辑距离=2 匹配到毫无公共字符的 2 字词）
            var scored = new List<SuggestionCandidate>();
            for (int i = 0; i < _catalog.All.Count; i++)
            {
                string candidateName = _catalog.All[i].DisplayName;
                if (seen.Contains(candidateName))
                {
                    continue;
                }

                int distance = ComputeLevenshteinDistance(baseName, candidateName);
                bool isSubstring = candidateName.IndexOf(baseName, StringComparison.Ordinal) >= 0
                    || baseName.IndexOf(candidateName, StringComparison.Ordinal) >= 0;
                int sharedChars = CountSharedChars(baseName, candidateName);
                int minLen = Math.Min(baseName.Length, candidateName.Length);

                bool isFuzzyMatch = (distance == 1 && sharedChars > 0)
                    || (distance <= MaxLevenshteinDistance && minLen >= 3 && sharedChars > 0);

                if (isFuzzyMatch || isSubstring)
                {
                    int rankScore = isSubstring ? Math.Min(distance, 1) : distance;
                    scored.Add(new SuggestionCandidate(candidateName, rankScore, distance));
                }
            }

            scored.Sort((a, b) =>
            {
                int cmp = a.RankScore.CompareTo(b.RankScore);
                if (cmp != 0)
                {
                    return cmp;
                }

                cmp = a.Distance.CompareTo(b.Distance);
                if (cmp != 0)
                {
                    return cmp;
                }

                return StringComparer.Ordinal.Compare(a.DisplayName, b.DisplayName);
            });

            for (int i = 0; i < scored.Count && results.Count < MaxSuggestionsPerToken; i++)
            {
                if (seen.Add(scored[i].DisplayName))
                {
                    results.Add(scored[i].DisplayName);
                }
            }

            return results.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(results.ToArray());
        }

        private void ScanBareKeywords(
            string fieldName,
            string strippedText,
            List<string> bareWarnings)
        {
            if (string.IsNullOrWhiteSpace(strippedText))
            {
                return;
            }

            // 最长词条优先匹配并掩码已命中区间，避免如“连携储备”重复触发“连携”告警
            char[] buffer = strippedText.ToCharArray();
            var reportedNames = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < _keywordsByLengthDesc.Count; i++)
            {
                string displayName = _keywordsByLengthDesc[i].DisplayName;
                if (string.IsNullOrEmpty(displayName) || displayName.Length > buffer.Length)
                {
                    continue;
                }

                int searchStart = 0;
                while (searchStart <= buffer.Length - displayName.Length)
                {
                    int matchIndex = IndexOfInBuffer(buffer, displayName, searchStart);
                    if (matchIndex < 0)
                    {
                        break;
                    }

                    if (reportedNames.Add(displayName))
                    {
                        bareWarnings.Add($"{fieldName}: 检测到未加方括号的裸关键词 '{displayName}'，建议写作 【{displayName}】。");
                    }

                    for (int k = 0; k < displayName.Length; k++)
                    {
                        buffer[matchIndex + k] = '\0';
                    }

                    searchStart = matchIndex + displayName.Length;
                }
            }
        }

        private static void CheckForbiddenSymbols(
            string fieldName,
            string text,
            List<string> forbiddenWarnings)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            int count = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == ForbiddenPlayTriangle)
                {
                    count++;
                }
            }

            if (count > 0)
            {
                forbiddenWarnings.Add($"{fieldName}: 检测到禁用符号 U+25B6（共 {count} 处），请改用 ASCII '>' 或中文文本。");
            }
        }

        private static string StripBracketedSpans(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(text.Length);
            int index = 0;
            while (index < text.Length)
            {
                if (text[index] == KeywordTextParser.TokenOpenBracket)
                {
                    int closeIndex = FindMatchingClosingBracket(text, index);
                    if (closeIndex >= 0)
                    {
                        sb.Append(' ');
                        index = closeIndex + 1;
                        continue;
                    }
                }

                sb.Append(text[index]);
                index++;
            }

            return sb.ToString();
        }

        private static int FindMatchingClosingBracket(string text, int openBracketIndex)
        {
            for (int i = openBracketIndex + 1; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == KeywordTextParser.TokenCloseBracket)
                {
                    return i;
                }

                if (ch == KeywordTextParser.TokenOpenBracket)
                {
                    return -1;
                }
            }

            return -1;
        }

        private static int IndexOfInBuffer(char[] buffer, string target, int startIndex)
        {
            int limit = buffer.Length - target.Length;
            for (int i = startIndex; i <= limit; i++)
            {
                bool matched = true;
                for (int j = 0; j < target.Length; j++)
                {
                    if (buffer[i + j] != target[j])
                    {
                        matched = false;
                        break;
                    }
                }

                if (matched)
                {
                    return i;
                }
            }

            return -1;
        }

        private static int CountSharedChars(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
            {
                return 0;
            }

            int shared = 0;
            for (int i = 0; i < a.Length; i++)
            {
                if (b.IndexOf(a[i]) >= 0)
                {
                    shared++;
                }
            }

            return shared;
        }

        private static int ComputeLevenshteinDistance(string a, string b)
        {
            if (string.IsNullOrEmpty(a))
            {
                return string.IsNullOrEmpty(b) ? 0 : b.Length;
            }

            if (string.IsNullOrEmpty(b))
            {
                return a.Length;
            }

            int m = a.Length;
            int n = b.Length;
            var prev = new int[n + 1];
            var curr = new int[n + 1];

            for (int j = 0; j <= n; j++)
            {
                prev[j] = j;
            }

            for (int i = 1; i <= m; i++)
            {
                curr[0] = i;
                char ca = a[i - 1];
                for (int j = 1; j <= n; j++)
                {
                    int cost = ca == b[j - 1] ? 0 : 1;
                    int del = prev[j] + 1;
                    int ins = curr[j - 1] + 1;
                    int sub = prev[j - 1] + cost;
                    curr[j] = Math.Min(Math.Min(del, ins), sub);
                }

                int[] swap = prev;
                prev = curr;
                curr = swap;
            }

            return prev[n];
        }

        private static HashSet<string> BuildImplementedKeywordIdSet(
            KeywordCatalog catalog,
            IEnumerable<string> additionalImplementedKeywordIds)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);

            IReadOnlyDictionary<string, EffectDefinition> effectDefs = EffectDefinition.CreateAllEffectDefinitions(catalog);
            foreach (string effectId in effectDefs.Keys)
            {
                set.Add(effectId);
            }

            for (int i = 0; i < BuiltInImplementedKeywordIds.Length; i++)
            {
                set.Add(BuiltInImplementedKeywordIds[i]);
            }

            if (additionalImplementedKeywordIds != null)
            {
                foreach (string extraId in additionalImplementedKeywordIds)
                {
                    if (!string.IsNullOrWhiteSpace(extraId))
                    {
                        set.Add(extraId.Trim());
                    }
                }
            }

            return set;
        }

        private static IReadOnlyList<KeywordDefinition> SortKeywordsByDisplayNameLengthDesc(
            IReadOnlyList<KeywordDefinition> definitions)
        {
            if (definitions == null || definitions.Count == 0)
            {
                return Array.Empty<KeywordDefinition>();
            }

            var list = new List<KeywordDefinition>(definitions);
            list.Sort((a, b) =>
            {
                int cmp = b.DisplayName.Length.CompareTo(a.DisplayName.Length);
                return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.DisplayName, b.DisplayName);
            });

            return Array.AsReadOnly(list.ToArray());
        }

        private readonly struct SuggestionCandidate
        {
            public readonly string DisplayName;
            public readonly int RankScore;
            public readonly int Distance;

            public SuggestionCandidate(string displayName, int rankScore, int distance)
            {
                DisplayName = displayName;
                RankScore = rankScore;
                Distance = distance;
            }
        }
    }
}
